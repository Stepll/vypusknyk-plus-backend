using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

/// <summary>
/// Rules of the table: a column that is missing and an empty cell change nothing, «-» clears the field.
/// So a table with only names and prices is enough to change prices.
/// </summary>
public partial class ProductSheetService(AppDbContext db, IImageService images) : IProductSheetService
{
    private const int MaxRows = 2000, MaxPhotos = 20, MaxSourceLength = 1000;
    private const string Id = "ID", Photos = "Фото", Yes = "Так", No = "Ні", Active = "Активний", Hidden = "Прихований", Removed = "Видалений";

    private static readonly NumberFormatInfo Ukrainian = new() { NumberDecimalSeparator = "," };
    private static readonly SaveProductRequestValidator Validator = new();

    private sealed record Categories(List<ProductCategory> All)
    {
        public ProductCategory? Of(long id) => All.FirstOrDefault(c => c.Id == id);
        public ProductCategory? Of(string name) => All.FirstOrDefault(c => Key(c.Name) == Key(name));
    }

    /// <param name="Property">Where the validator reports what is wrong with the field</param>
    /// <param name="Set">Gets the text of the cell, "" to clear the field</param>
    private sealed record Field(string Name, string Property, Func<SaveProductRequest, Categories, string> Show, Action<SaveProductRequest, string, Categories> Set);

    private static readonly Field[] Fields =
    [
        new("Назва", nameof(SaveProductRequest.Name), (p, _) => OneLine(p.Name), (p, text, _) => p.Name = OneLine(text)),
        new("Артикул", nameof(SaveProductRequest.Sku), (p, _) => p.Sku ?? "", (p, text, _) => p.Sku = OneLine(text)),
        new("Ціна", nameof(SaveProductRequest.Price), (p, _) => p.Price == 0 ? "" : p.Price.ToString("0.##", Ukrainian), (p, text, _) => p.Price = Number(text)),
        new("Мін. кількість", nameof(SaveProductRequest.MinOrder), (p, _) => p.MinOrder.ToString(), (p, text, _) => p.MinOrder = text == "" ? 1 : Whole(text)),
        new("Наявність", nameof(SaveProductRequest.Availability), (p, _) => ProductAvailability.Labels.GetValueOrDefault(p.Availability ?? "", ""), (p, text, _) => p.Availability = Availability(text)),
        new("Категорія", nameof(SaveProductRequest.CategoryId), (p, c) => c.Of(p.CategoryId)?.Name ?? "", SetCategory),
        new("Підкатегорія", nameof(SaveProductRequest.SubcategoryId),
            (p, c) => c.Of(p.CategoryId)?.Subcategories.FirstOrDefault(s => s.Id == p.SubcategoryId)?.Name ?? "", SetSubcategory),
        new("Опис", nameof(SaveProductRequest.Description), (p, _) => p.Description.ReplaceLineEndings("\n").Trim(), (p, text, _) => p.Description = text.ReplaceLineEndings("\n")),
        new("Колір для фільтра", nameof(SaveProductRequest.Color), (p, _) => ProductColors.NameOf(p.Color), (p, text, _) => p.Color = Color(text)),
        new("Теги", nameof(SaveProductRequest.Tags), (p, _) => string.Join(", ", p.Tags),
            (p, text, _) => p.Tags = [.. text.Split([',', ';', '\n']).Select(OneLine).Where(t => t != "").Distinct(StringComparer.OrdinalIgnoreCase)]),
        new("Популярний", nameof(SaveProductRequest.Popular), (p, _) => p.Popular ? Yes : No, (p, text, _) => p.Popular = Flag(text)),
        new("Новинка", nameof(SaveProductRequest.IsNew), (p, _) => p.IsNew ? Yes : No, (p, text, _) => p.IsNew = Flag(text)),
        new("Група варіантів", nameof(SaveProductRequest.VariantGroup), (p, _) => p.VariantGroup ?? "", (p, text, _) => p.VariantGroup = OneLine(text)),
        new("Вага, г", "Package.WeightGrams", (p, _) => p.Package?.WeightGrams?.ToString() ?? "", (p, text, _) => Package(p).WeightGrams = text == "" ? null : Whole(text)),
        new("Довжина пакування, см", "Package.LengthCm", (p, _) => Size(p.Package?.LengthCm), (p, text, _) => Package(p).LengthCm = Size(text)),
        new("Ширина пакування, см", "Package.WidthCm", (p, _) => Size(p.Package?.WidthCm), (p, text, _) => Package(p).WidthCm = Size(text)),
        new("Висота пакування, см", "Package.HeightCm", (p, _) => Size(p.Package?.HeightCm), (p, text, _) => Package(p).HeightCm = Size(text)),
        new("Статус", nameof(SaveProductRequest.IsDeleted), (p, _) => !p.IsDeleted ? Active : p.IsRemoved == true ? Removed : Hidden, (p, text, _) => (p.IsDeleted, p.IsRemoved) = Status(text)),
    ];

    // Names from the older files and those that come to mind first
    private static readonly Dictionary<string, string> OtherNames = new()
    {
        ["мінімальна кількість"] = "мін. кількість", ["мін. замовлення"] = "мін. кількість", ["мін. замовлення (шт)"] = "мін. кількість",
        ["ціна, грн"] = "ціна", ["ціна (грн)"] = "ціна", ["популярне"] = "популярний", ["фотографії"] = "фото",
        ["код товару"] = "артикул", ["sku"] = "артикул", ["вага (г)"] = "вага, г", ["вага г"] = "вага, г",
    };

    // The older files had numbers next to the names. The names say the same
    private static readonly string[] Ignored = ["категорія id", "підкатегорія id"];

    private sealed record Table(string Sheet, int HeaderIndex, List<string> Headers, Dictionary<string, int> Columns, List<string[]> Rows);

    public async Task<ProductImportResponse> ImportAsync(ProductImportRequest request, bool save)
    {
        var tables = (request.Sheets ?? []).Select(ReadTable).OfType<Table>().ToList();
        if (tables.Count == 0) throw new ArgumentException("Не знайшов у файлі колонки «Назва» або «ID». Візьміть за основу файл із кнопки «Експорт» чи «Шаблон»");
        if (tables.Sum(t => t.Rows.Count) > MaxRows) throw new ArgumentException($"Забагато рядків. За один раз можна до {MaxRows}");

        var categories = new Categories(await db.ProductCategories.Include(c => c.Subcategories).AsNoTracking().ToListAsync());
        var query = db.Products.IgnoreQueryFilters().Include(p => p.Images).AsQueryable();
        var products = await (save ? query : query.AsNoTracking()).OrderBy(p => p.Id).ToListAsync();
        // The admin does not see the removed ones, so a row with such a name is a new product
        var byName = products.Where(p => !p.IsRemoved).ToLookup(p => Key(p.Name));
        var byId = products.ToDictionary(p => p.Id);
        var skus = products.Where(p => p.Sku is not null).DistinctBy(p => Key(p.Sku)).ToDictionary(p => Key(p.Sku), p => p.Id);
        var takenSkus = new HashSet<string>();

        var known = new Dictionary<string, string>();
        foreach (var name in categories.All.SelectMany(c => ProductAttributeSets.For(c.Name)).Select(a => a.Name).Concat(products.SelectMany(p => p.Attributes).Select(a => a.Name)))
            known.TryAdd(Key(name), name);

        var unknown = new Dictionary<string, string>();
        var rows = new List<ProductImportRow>();
        var toSave = new List<(ProductImportRow Row, Product? Product, SaveProductRequest Next)>();
        var taken = new Dictionary<string, string>(); // a product or a new name -> the row that has it

        foreach (var table in tables)
        {
            var attributes = new List<(int Column, string Name)>();
            foreach (var (key, column) in table.Columns)
            {
                if (IsColumn(key)) continue;
                if (known.TryGetValue(key, out var name)) attributes.Add((column, name));
                else if (table.Rows.Any(r => r[column] != ""))
                {
                    unknown.TryAdd(key, OneLine(table.Headers[column]));
                    if (request.AddUnknown) attributes.Add((column, unknown[key]));
                }
            }

            for (var i = 0; i < table.Rows.Count; i++)
            {
                var cells = table.Rows[i];
                if (cells.All(c => c == "")) continue;

                var row = new ProductImportRow { Sheet = table.Sheet, Row = table.HeaderIndex + i + 2 };
                rows.Add(row);
                string Cell(string name) => table.Columns.TryGetValue(Key(name), out var column) ? cells[column] : "";

                var product = Find(Cell(Id), Cell("Назва"), byId, byName, row.Errors);
                var found = row.Errors.Count == 0;
                var old = product is null ? new SaveProductRequest { Attributes = [] } : ToRequest(product);
                var next = product is null ? new SaveProductRequest { Attributes = [], CategoryId = CategoryOfSheet(table.Sheet, categories), IsDeleted = request.HideNew } : ToRequest(product);

                var wrong = new HashSet<string>();
                foreach (var field in Fields)
                {
                    var text = Cell(field.Name);
                    if (text == "" || field.Property == nameof(next.SubcategoryId) && wrong.Contains(nameof(next.CategoryId))) continue;
                    try { field.Set(next, IsClear(text) ? "" : text, categories); }
                    catch (ArgumentException e)
                    {
                        wrong.Add(field.Property);
                        row.Errors.Add($"{field.Name}: {e.Message}");
                    }
                }

                if (cells.Any(c => FormulaError().IsMatch(c))) row.Errors.Add("У рядку є клітинка з помилкою формули");

                var order = categories.Of(next.CategoryId) is { } category ? ProductAttributeSets.For(category.Name).ConvertAll(a => a.Name) : [];
                foreach (var (column, name) in attributes)
                    if (cells[column] is var value and not "") SetAttribute(next.Attributes!, name, IsClear(value) ? "" : value, order);
                try { next.Attributes = ProductAttribute.Clean(next.Attributes!); }
                catch (ArgumentException e) { row.Errors.Add(e.Message); }

                // When it is not clear which product this is, the rest would only confuse
                if (found)
                {
                    row.Errors.AddRange(Validator.Validate(next).Errors.Where(e => !wrong.Contains(e.PropertyName)).Select(e => e.ErrorMessage));
                    if (categories.Of(next.CategoryId) is null && !wrong.Contains(nameof(next.CategoryId))) row.Errors.Add("Вкажіть категорію");
                    if (Key(next.Sku) is var sku and not "" && sku != Key(old.Sku))
                    {
                        if (skus.TryGetValue(sku, out var owner) && owner != product?.Id) row.Errors.Add($"Артикул «{next.Sku}» уже має товар з ID {owner}");
                        else if (!takenSkus.Add(sku)) row.Errors.Add($"Артикул «{next.Sku}» у таблиці вказано двічі");
                    }
                }

                row.Photos = NewPhotos(Cell(Photos), product?.Images ?? [], row.Errors);
                row.ProductId = product?.Id;
                row.Name = next.Name == "" ? Cell("Назва") : next.Name;
                row.Hidden = next.IsDeleted;
                row.Changes = Changes(old, next, categories);

                var identity = product is null ? "name " + Key(row.Name) : $"id {product.Id}";
                if (found && !taken.TryAdd(identity, row.Sheet == "" ? "цьому списку вище" : $"рядку {row.Row} аркуша «{row.Sheet}»")) row.Errors.Add($"Цей товар уже є в {taken[identity]}");

                row.Status = row.Errors.Count > 0 ? ProductImportRow.Error
                    : product is null ? ProductImportRow.New
                    : row.Changes.Count > 0 || row.Photos.Count > 0 ? ProductImportRow.Changed : ProductImportRow.Same;
                if (row.Status is ProductImportRow.New || row.Changes.Count > 0 && row.Status is ProductImportRow.Changed) toSave.Add((row, product, next));
            }
        }

        if (save) await SaveAsync(toSave);
        return new ProductImportResponse(rows, [.. unknown.Values]);
    }

    private async Task SaveAsync(List<(ProductImportRow Row, Product? Product, SaveProductRequest Next)> rows)
    {
        var now = DateTime.UtcNow;
        var added = new List<(ProductImportRow Row, Product Product)>();
        foreach (var (row, saved, next) in rows)
        {
            // The shop shows newer products first, so the first row has to be the newest
            var product = saved ?? new Product { CreatedAt = now.AddMilliseconds(-added.Count) };
            AdminService.Apply(product, next);
            if (saved is not null) continue;
            db.Products.Add(product);
            added.Add((row, product));
        }
        await db.SaveChangesAsync(); // all or nothing
        foreach (var (row, product) in added) row.ProductId = product.Id;
    }

    /// <summary>The name belongs to a column of the table, so a characteristic can't be called like that</summary>
    public static bool IsColumn(string name)
    {
        var key = Key(name);
        key = OtherNames.GetValueOrDefault(key, key);
        return key == Key(Id) || key == Key(Photos) || Ignored.Contains(key) || Fields.Any(f => Key(f.Name) == key);
    }

    private static Table? ReadTable(ProductImportSheet sheet)
    {
        var rows = (sheet.Rows ?? []).ConvertAll(r => (r ?? []).ConvertAll(Text));
        // Somebody may have written a title above the table
        var header = rows.FindIndex(0, Math.Min(rows.Count, 10), r => r.Any(c => Key(c) is "назва" or "id"));
        if (header < 0) return null;

        var columns = new Dictionary<string, int>();
        for (var i = 0; i < rows[header].Count; i++)
        {
            var key = Key(rows[header][i]);
            key = OtherNames.GetValueOrDefault(key, key);
            if (key != "" && !columns.TryAdd(key, i)) throw new ArgumentException($"На аркуші «{sheet.Name}» дві колонки «{rows[header][i]}». Залиште одну");
        }

        var width = rows[header].Count;
        var filled = rows.Skip(header + 1).Select(r => Enumerable.Range(0, width).Select(i => i < r.Count ? r[i] : "").ToArray()).ToList();
        // Formatting leaves many empty rows at the end
        return new Table(sheet.Name ?? "", header, rows[header], columns, filled.GetRange(0, filled.FindLastIndex(r => r.Any(c => c != "")) + 1));
    }

    private static Product? Find(string id, string name, Dictionary<long, Product> byId, ILookup<string, Product> byName, List<string> errors)
    {
        if (id != "" && !IsClear(id))
        {
            if (long.TryParse(id, out var number) && byId.TryGetValue(number, out var product)) return product;
            errors.Add($"Товару з ID {id} немає. Для нового товару залиште ID порожнім");
            return null;
        }
        // Without an ID the name decides, so the same file can be loaded again and nothing is added twice
        var same = byName[Key(name)].ToList();
        if (name == "" || IsClear(name)) errors.Add("Вкажіть назву");
        else if (same.Count > 1) errors.Add($"Товарів із такою назвою кілька (ID {string.Join(", ", same.Select(p => p.Id))}). Вкажіть ID");
        return same.Count == 1 ? same[0] : null;
    }

    private static List<ProductImportChange> Changes(SaveProductRequest old, SaveProductRequest next, Categories categories) =>
    [
        .. Fields.Select(f => new ProductImportChange(f.Name, f.Show(old, categories), f.Show(next, categories)))
            .Concat(next.Attributes!.Concat(old.Attributes!).Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(name => new ProductImportChange(name, ValueOf(old, name), ValueOf(next, name))))
            .Where(c => c.Old != c.New),
    ];

    private static string ValueOf(SaveProductRequest product, string name) =>
        product.Attributes!.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value ?? "";

    private static SaveProductRequest ToRequest(Product p) => new()
    {
        Name = p.Name, Description = p.Description, Price = p.Price, MinOrder = p.MinOrder, CategoryId = p.CategoryId, SubcategoryId = p.SubcategoryId,
        Color = p.Color, Tags = p.Tags, Attributes = [.. p.Attributes], Popular = p.Popular, IsNew = p.IsNew, IsDeleted = p.IsDeleted, IsRemoved = p.IsRemoved,
        Sku = p.Sku ?? "", Availability = p.Availability, VariantGroup = p.VariantGroup ?? "",
        Package = new() { WeightGrams = p.WeightGrams, LengthCm = p.PackageLengthCm, WidthCm = p.PackageWidthCm, HeightCm = p.PackageHeightCm },
    };

    /// <summary>A new characteristic goes where it stands in the set of the category: buyers see them in this order</summary>
    private static void SetAttribute(List<ProductAttribute> list, string name, string value, List<string> order)
    {
        var at = list.FindIndex(a => Key(a.Name) == Key(name));
        if (value == "") { if (at >= 0) list.RemoveAt(at); return; }
        if (at >= 0) { list[at] = list[at] with { Value = value }; return; }
        var place = order.IndexOf(name);
        var before = place < 0 ? list.Count - 1 : list.FindLastIndex(a => order.IndexOf(a.Name) is >= 0 and var other && other < place);
        list.Insert(before + 1, new ProductAttribute(name, value));
    }

    private static List<string> NewPhotos(string cell, IEnumerable<ProductImage> saved, List<string> errors)
    {
        var photos = new List<string>();
        if (IsClear(cell)) return photos; // photos are removed one by one in the form of the product
        foreach (var part in PhotoSeparators().Split(cell))
        {
            // A link ends at the first space, a name of a file may have spaces inside
            var link = LinkAtStart().Match(part);
            if (link.Success) photos.Add(link.Value.Trim().TrimEnd(','));
            photos.AddRange(part[link.Length..].Split(',').Select(p => p.Trim()).Where(p => p != ""));
        }
        photos = photos.Distinct().Where(photo => !saved.Any(i => photo.EndsWith("/" + i.ImageKey, StringComparison.Ordinal) || photo.Equals(i.Source, StringComparison.OrdinalIgnoreCase))).ToList();

        errors.AddRange(photos.Where(p => p.Length > MaxSourceLength || !IsLink(p) && !PhotoFile().IsMatch(p))
            .Select(p => $"Фото: «{(p.Length > 80 ? p[..80] + "…" : p)}» не схоже на посилання чи назву файлу JPG, PNG або WebP"));
        if (photos.Count > MaxPhotos) errors.Add($"Фото: за один раз можна додати до {MaxPhotos}");
        return photos;
    }

    private static bool IsLink(string text) => Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    [GeneratedRegex(@"[\r\n;]+|[\s,]+(?=https?://)", RegexOptions.IgnoreCase)]
    private static partial Regex PhotoSeparators();

    [GeneratedRegex(@"^\s*https?://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex LinkAtStart();

    [GeneratedRegex(@"^[^/\\]+\.(jpe?g|png|webp)$", RegexOptions.IgnoreCase)]
    private static partial Regex PhotoFile();

    private static void SetCategory(SaveProductRequest product, string text, Categories categories)
    {
        var category = categories.Of(text) ?? throw new ArgumentException($"немає категорії «{text}». Є: {string.Join(", ", categories.All.OrderBy(c => c.Order).Select(c => c.Name))}");
        if (category.Id == product.CategoryId) return;
        product.CategoryId = category.Id;
        product.SubcategoryId = null; // it belongs to the former category
    }

    private static void SetSubcategory(SaveProductRequest product, string text, Categories categories)
    {
        if (text == "") { product.SubcategoryId = null; return; }
        if (categories.Of(product.CategoryId) is not { } category) return; // the missing category is reported already
        product.SubcategoryId = category.Subcategories.FirstOrDefault(s => Key(s.Name) == Key(text))?.Id
            ?? throw new ArgumentException($"у категорії «{category.Name}» немає «{text}»" +
                (category.Subcategories.Count > 0 ? $". Є: {string.Join(", ", category.Subcategories.OrderBy(s => s.Order).Select(s => s.Name))}" : ""));
    }

    private static decimal Number(string text)
    {
        if (text == "") throw new ArgumentException("не можна стерти");
        var digits = NotNumber().Replace(text, "").Replace(',', '.');
        return decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) && decimal.Round(number, 2) == number
            ? number : throw new ArgumentException($"«{text}» не схоже на число. Приклад: 65 або 65,50");
    }

    [GeneratedRegex(@"\s|грн\.?|₴|uah", RegexOptions.IgnoreCase)]
    private static partial Regex NotNumber();

    private static int Whole(string text) => Number(text.Replace("шт.", "").Replace("шт", "")) is var number && number % 1 == 0 && number < int.MaxValue
        ? (int)number : throw new ArgumentException($"«{text}» має бути цілим числом");

    private static ProductPackage Package(SaveProductRequest product) => product.Package ??= new();
    private static string Size(decimal? size) => size?.ToString("0.#", Ukrainian) ?? "";
    private static decimal? Size(string text) => text == "" ? null
        : Number(text.Replace("см", "")) is var size && decimal.Round(size, 1) == size ? size : throw new ArgumentException($"«{text}»: після коми може бути одна цифра");

    private static string Availability(string text) => text == "" ? ProductAvailability.MadeToOrder
        : ProductAvailability.Labels.FirstOrDefault(l => Key(l.Value) == Key(text)).Key
            ?? throw new ArgumentException($"«{text}» має бути одним із: {string.Join(", ", ProductAvailability.Labels.Values)}");

    private static string? Color(string text) => text == "" ? null
        : ProductColors.SlugOf(text) ?? throw new ArgumentException($"немає кольору «{text}». Є: {string.Join(", ", ProductColors.Names)}");

    private static bool Flag(string text) => Key(text) switch
    {
        "так" or "yes" or "true" or "1" or "+" => true,
        "" or "ні" or "no" or "false" or "0" => false,
        _ => throw new ArgumentException($"«{text}» має бути «{Yes}» або «{No}»"),
    };

    private static (bool Hidden, bool Removed) Status(string text) => Key(text) switch
    {
        "" or "активний" => (false, false),
        "прихований" or "приховано" => (true, false),
        "видалений" or "видалено" => (true, true),
        _ => throw new ArgumentException($"«{text}» має бути «{Active}», «{Hidden}» або «{Removed}»"),
    };

    [GeneratedRegex(@"^#(N/A|REF!|VALUE!|DIV/0!|NAME\?|NUM!|NULL!)$")]
    private static partial Regex FormulaError();

    private static bool IsClear(string text) => text is "-" or "–" or "—";

    private static string Text(JsonElement cell) => cell.ValueKind switch
    {
        JsonValueKind.String => cell.GetString()!.Trim(),
        JsonValueKind.Number => cell.TryGetDecimal(out var number) ? number.ToString("0.##########", Ukrainian) : cell.GetRawText(),
        JsonValueKind.True => Yes,
        JsonValueKind.False => No,
        _ => "",
    };

    private static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>For comparing names that people type: letter case, spaces and the kind of quotes do not matter</summary>
    internal static string Key(string? text) =>
        Apostrophes().Replace(Quotes().Replace(OneLine(text ?? ""), "\""), "'").TrimEnd('*', ':', ' ').ToLowerInvariant();

    [GeneratedRegex("[«»“”„‟]")]
    private static partial Regex Quotes();

    [GeneratedRegex("[’‘ʼ`´]")]
    private static partial Regex Apostrophes();
}
