using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services.Assistant;

/// <summary>
/// Filling in products by the AI assistant of an admin. The rules are those of the Excel table, see ProductSheetService.
/// The assistant first gets a preview with a number, and saving takes only this number: what the person agreed to is what is saved,
/// and a long price list is not written twice. New products are always hidden, only a person opens them to buyers.
/// </summary>
public class ProductAssistant(AppDbContext db, IProductSheetService sheets, IAdminService admin, IRemoteImages remoteImages, IMemoryCache cache,
    ICurrentAdminProvider current, IOptions<EmailSettings> links)
{
    private const int MaxProducts = 50, MaxPhotosAtOnce = 20, DetailsUpTo = 10;
    // An assistant does not wait for an answer longer than about a minute, and one download may take 30 seconds
    private static readonly TimeSpan PreviewLife = TimeSpan.FromHours(3), TimeForPhotos = TimeSpan.FromSeconds(20);

    private sealed record Photo(long ProductId, string Product, string Url);

    private sealed class Preview(long? adminId, ProductImportRequest request, ILookup<int, string> notes, string rows)
    {
        public long? AdminId { get; } = adminId;
        public ProductImportRequest Request { get; } = request;
        public ILookup<int, string> Notes { get; } = notes;
        public string Rows { get; } = rows;

        // An assistant that got tired of waiting calls again while the first call is still working
        public SemaphoreSlim Lock { get; } = new(1, 1);
        public List<ProductImportRow>? Saved { get; set; }
        public Queue<Photo> Photos { get; set; } = [];
        public List<(Photo Photo, string Problem)> Failed { get; } = [];
        public int Added { get; set; }
    }

    private string Link(long productId) => $"{links.Value.AdminPanelUrl.TrimEnd('/')}/products/{productId}";

    public async Task<object> ProductsAsync(string? search, string? category, bool? hidden, int limit)
    {
        var query = db.Products.IgnoreQueryFilters().Where(p => !p.IsRemoved).AsNoTracking().Include(p => p.Category).Include(p => p.Subcategory).Include(p => p.Images).AsQueryable();
        if (!string.IsNullOrWhiteSpace(category))
        {
            var id = (await CategoryAsync(category)).Id;
            query = query.Where(p => p.CategoryId == id);
        }
        if (hidden is { } only) query = query.Where(p => p.IsDeleted == only);

        var words = ProductSheetService.Key(search).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = (await query.OrderBy(p => p.CategoryId).ThenBy(p => p.Id).ToListAsync())
            .Where(p => ProductSheetService.Key($"{p.Id} {p.Sku} {p.Name} {p.Category?.Name} {p.Subcategory?.Name} {string.Join(' ', p.Tags)}") is var text && words.All(text.Contains)).ToList();
        var full = found.Count <= DetailsUpTo;
        limit = Math.Clamp(limit, 1, 200);

        return new
        {
            found = found.Count, hidden = found.Count(p => p.IsDeleted),
            products = found.Take(limit).Select(p => new
            {
                id = p.Id, name = p.Name, price_uah = p.Price, min_quantity = p.MinOrder, category = p.Category?.Name, subcategory = p.Subcategory?.Name,
                sku = p.Sku, availability = ProductAvailability.Labels.GetValueOrDefault(p.Availability), variant_group = p.VariantGroup,
                hidden = p.IsDeleted ? true : (bool?)null, not_filled = Empty(p),
                weight_g = full ? p.WeightGrams : null, package_cm = full ? new[] { p.PackageLengthCm, p.PackageWidthCm, p.PackageHeightCm } is var size && size.Any(s => s is not null) ? size : null : null,
                description = full ? Text(p.Description) : null, filter_color = full ? Text(ProductColors.NameOf(p.Color)) : null,
                tags = full && p.Tags.Length > 0 ? p.Tags : null, popular = full && p.Popular ? true : (bool?)null, is_new = full && p.IsNew ? true : (bool?)null,
                characteristics = full && p.Attributes.Count > 0 ? p.Attributes.Select(a => a.ToString()) : null, photos = p.Images.Count, url = Link(p.Id),
            }),
            more = found.Count > limit ? "Показано не всі. Звузьте умови або збільште limit (до 200)"
                : full ? null : $"Опис, характеристики й теги видно, коли знайдено до {DetailsUpTo} товарів: уточніть search",
        };
    }

    public async Task<object> FieldsAsync(string? category)
    {
        var categories = await db.ProductCategories.AsNoTracking().Include(c => c.Subcategories).OrderBy(c => c.Order).ThenBy(c => c.Id).ToListAsync();
        var chosen = string.IsNullOrWhiteSpace(category) ? null : await CategoryAsync(category);
        var set = chosen is null ? null : ProductAttributeSets.For(chosen.Name);
        var own = chosen is null ? null : (await db.Products.IgnoreQueryFilters().AsNoTracking().Where(p => p.CategoryId == chosen.Id).ToListAsync())
            .SelectMany(p => p.Attributes).Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(name => !set!.Exists(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))).ToList();
        return new
        {
            categories = categories.Select(c => new { name = c.Name, subcategories = c.Subcategories.OrderBy(s => s.Order).Select(s => s.Name) }),
            filter_colors = ProductColors.Names,
            characteristics_of = chosen?.Name,
            characteristics = set?.Select(a => new { name = a.Name, usual_values = a.Options.Length > 0 ? a.Options : null, hint = a.Hint }),
            other_characteristics_in_use = own is { Count: > 0 } ? own : null,
            next = chosen is null ? "Щоб побачити назви характеристик, викличте ще раз із category"
                : "Звичні значення це приклади, можна писати й інші. Заповнюйте лише те, що відомо з джерела",
        };
    }

    public async Task<object> PreviewAsync(List<AssistantProduct>? products)
    {
        if (products is null || products.Count == 0) throw new ArgumentException("Передайте хоча б один товар");
        if (products.Count > MaxProducts) throw new ArgumentException($"За один раз можна до {MaxProducts} товарів. Поділіть перелік на частини");
        var (sheet, notes) = ToSheet(products);
        return await PreviewAsync(new() { Sheets = [sheet], AddUnknown = true, HideNew = true }, notes, null);
    }

    private async Task<object> PreviewAsync(ProductImportRequest request, ILookup<int, string> notes, string? reason)
    {
        var result = await sheets.ImportAsync(request, save: false);
        string? id = null;
        if (result.Rows.Exists(IsReady))
        {
            id = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
            cache.Set(CacheKey(id), new Preview(current.GetCurrent().AdminId, request, notes, Snapshot(result)), PreviewLife);
        }

        int Count(string status) => result.Rows.Count(r => r.Status == status);
        return new
        {
            done = false, reason, preview_id = id,
            @new = Count(ProductImportRow.New), changed = Count(ProductImportRow.Changed), unchanged = Count(ProductImportRow.Same), with_errors = Count(ProductImportRow.Error),
            products = result.Rows.Select(r => new
            {
                number_in_list = Number(r), id = r.ProductId, name = r.Name,
                result = r.Status switch
                {
                    ProductImportRow.New => "новий, збережеться прихованим",
                    ProductImportRow.Changed => r.Hidden ? "зміни у прихованому товарі" : "зміни, покупці побачать їх одразу",
                    ProductImportRow.Same => "без змін",
                    _ => "помилка, не збережеться",
                },
                errors = r.Errors.Count > 0 ? r.Errors : null,
                warnings = notes[Number(r)].Any() ? notes[Number(r)] : null,
                changes = IsReady(r) ? r.Changes.Select(c => Describe(c, r.Status == ProductImportRow.New)) : null,
                photos_to_add = IsReady(r) && r.Photos.Count > 0 ? r.Photos.Count : (int?)null,
            }),
            new_characteristic_names = result.UnknownColumns.Count > 0 ? result.UnknownColumns : null,
            new_names_hint = result.UnknownColumns.Count > 0 ? "Таких характеристик на сайті ще немає. Якщо серед назв із product_fields є схожа, візьміть її" : null,
            next = id is null ? "Зберігати нічого. Виправте помилки й викличте preview_products ще раз"
                : "Нічого не збережено. Покажіть це користувачу і після його згоди викличте save_products з цим preview_id. Товари з помилками й без змін пропускаються",
        };
    }

    public async Task<object> SaveAsync(string? previewId, CancellationToken ct = default)
    {
        var key = CacheKey(previewId);
        if (cache.Get<Preview>(key) is not { } preview || preview.AdminId != current.GetCurrent().AdminId)
            throw new KeyNotFoundException("Такого перегляду немає або минуло більше ніж 3 години. Перевірте через products, чи товари вже збережено, і якщо ні, викличте preview_products ще раз");

        await preview.Lock.WaitAsync(ct);
        try
        {
            if (preview.Saved is null)
            {
                if (Snapshot(await sheets.ImportAsync(preview.Request, save: false)) != preview.Rows)
                {
                    cache.Remove(key);
                    return await PreviewAsync(preview.Request, preview.Notes, "Поки чекали на згоду, товари на сайті змінилися. Ось новий перегляд");
                }
                preview.Saved = (await sheets.ImportAsync(preview.Request, save: true)).Rows.FindAll(IsReady);
                preview.Photos = new(preview.Saved.SelectMany(r => r.Photos.Select(url => new Photo(r.ProductId!.Value, r.Name, url))));
            }
            await AddPhotosAsync(preview, ct);

            var hidden = preview.Saved.Exists(r => r.Status == ProductImportRow.New);
            return new
            {
                done = true,
                @new = preview.Saved.Count(r => r.Status == ProductImportRow.New), changed = preview.Saved.Count(r => r.Status == ProductImportRow.Changed),
                products = preview.Saved.Select(r => new { id = r.ProductId, name = r.Name, hidden = r.Hidden ? true : (bool?)null, url = Link(r.ProductId!.Value) }),
                photos_added = preview.Added, photos_left = preview.Photos.Count,
                photos_failed = preview.Failed.Count > 0 ? preview.Failed.Select(f => new { product = f.Photo.Product, link = f.Photo.Url, problem = f.Problem }) : null,
                next = preview.Photos.Count > 0 ? "Товари збережено, але додано ще не всі фото. Викличте save_products ще раз з тим самим preview_id"
                    : hidden ? "Нові товари приховані, покупці їх не бачать. Дайте користувачу посилання: там він перевірить картку й обере статус «Активний»" : null,
            };
        }
        finally
        {
            preview.Lock.Release();
        }
    }

    private async Task AddPhotosAsync(Preview preview, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < MaxPhotosAtOnce && clock.Elapsed < TimeForPhotos && preview.Photos.TryPeek(out var photo); i++)
        {
            try
            {
                var (content, type) = await remoteImages.DownloadAsync(photo.Url, ct);
                await using (content) await admin.UploadProductImageAsync(photo.ProductId, content, type, photo.Url);
                preview.Added++;
            }
            catch (ArgumentException e)
            {
                preview.Failed.Add((photo, e.Message));
            }
            preview.Photos.Dequeue(); // after any other failure the next call tries this photo again
        }
    }

    /// <summary>The same table a person would fill in. What can't get into it is told in the notes, by the number of the product in the list</summary>
    private static (ProductImportSheet Sheet, ILookup<int, string> Notes) ToSheet(List<AssistantProduct> products)
    {
        var notes = new List<(int Number, string Text)>();
        var characteristics = new List<Dictionary<string, string>>();
        var names = new Dictionary<string, string>(); // as they are compared -> as they are written
        for (var i = 0; i < products.Count; i++)
        {
            if (products[i] is not { } product || product.Id is null && string.IsNullOrWhiteSpace(product.Name))
                throw new ArgumentException($"Товар №{i + 1}: вкажіть id або name");
            var values = new Dictionary<string, string>();
            foreach (var c in product.Characteristics ?? [])
            {
                var (name, key) = ((c?.Name ?? "").Trim().TrimEnd(':', '*').Trim(), ProductSheetService.Key(c?.Name));
                if (key == "" || ProductSheetService.IsColumn(key)) notes.Add((i + 1, $"Характеристику «{name}» пропущено: так називається окреме поле товару"));
                else if (!values.TryAdd(key, c!.Value ?? "")) notes.Add((i + 1, $"Характеристика «{name}» вказана двічі, взято перше значення"));
                else names.TryAdd(key, name);
            }
            characteristics.Add(values);
        }

        List<string> headers = ["ID", "Назва", "Ціна", "Мін. кількість", "Категорія", "Підкатегорія", "Опис", "Колір для фільтра", "Теги", "Популярний", "Новинка", "Артикул", "Наявність", "Група варіантів",
            "Вага, г", "Довжина пакування, см", "Ширина пакування, см", "Висота пакування, см", "Фото", .. names.Values];
        var rows = new List<List<object?>> { headers.ConvertAll(h => (object?)h) };
        for (var i = 0; i < products.Count; i++)
        {
            var p = products[i];
            var photos = (p.PhotoLinks ?? []).ConvertAll(l => (l ?? "").Trim());
            var good = photos.FindAll(l => Uri.TryCreate(l, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && !l.Any(char.IsWhiteSpace));
            notes.AddRange(photos.Except(good).Select(l => (i + 1, $"Фото «{Cut(l, 80)}» пропущено: потрібне посилання, що починається з https://. Файл із комп'ютера додає людина в картці товару")));
            rows.Add(
            [
                p.Id, p.Name, p.PriceUah, p.MinQuantity, p.Category, p.Subcategory, p.Description, p.FilterColor, p.Tags is null ? null : string.Join(", ", p.Tags),
                p.Popular, p.IsNew, p.Sku, p.Availability, p.VariantGroup, p.WeightGrams, p.PackageLengthCm, p.PackageWidthCm, p.PackageHeightCm,
                string.Join("\n", good), .. names.Keys.Select(key => characteristics[i].GetValueOrDefault(key)),
            ]);
        }
        return (new("", rows.ConvertAll(r => r.ConvertAll(c => JsonSerializer.SerializeToElement(c)))), notes.ToLookup(n => n.Number, n => n.Text));
    }

    private async Task<ProductCategory> CategoryAsync(string name)
    {
        var all = await db.ProductCategories.AsNoTracking().OrderBy(c => c.Order).ToListAsync();
        return all.Find(c => ProductSheetService.Key(c.Name) == ProductSheetService.Key(name))
            ?? throw new ArgumentException($"Немає категорії «{name}». Є: {string.Join(", ", all.Select(c => c.Name))}");
    }

    private static string CacheKey(string? previewId) => $"product-preview:{previewId?.Trim().ToLowerInvariant()}";
    private static bool IsReady(ProductImportRow row) => row.Status is ProductImportRow.New or ProductImportRow.Changed;
    private static int Number(ProductImportRow row) => row.Row - 1; // the first row is the header
    private static string Snapshot(ProductImportResponse result) => JsonSerializer.Serialize(result.Rows);

    private static string Describe(ProductImportChange c, bool isNew) =>
        isNew ? $"{c.Field}: {Cut(c.New, 200)}" : $"{c.Field}: {Shown(c.Old)} → {Shown(c.New)}";

    private static string Shown(string value) => value == "" ? "порожньо" : Cut(value, 200);
    private static string Cut(string text, int length) => text.Length > length ? text[..length] + "…" : text;
    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static string? Empty(Product p)
    {
        List<string> empty = [];
        if (p.Images.Count == 0) empty.Add("фото");
        if (string.IsNullOrWhiteSpace(p.Description)) empty.Add("опис");
        if (p.Attributes.Count == 0) empty.Add("характеристики");
        if (p.SubcategoryId is null) empty.Add("підкатегорія");
        return empty.Count > 0 ? string.Join(", ", empty) : null;
    }
}
