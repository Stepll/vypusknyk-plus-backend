using System.IO.Compression;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services.Corel;
using VypusknykPlus.Application.ValueObjects;

namespace VypusknykPlus.Application.Services;

/// <summary>CorelDRAW files for printing ribbons: templates that the shop draws, and sheets with the names of an order made from them</summary>
public interface ICorelService
{
    Task<List<CorelFileResponse>> GetFilesAsync();
    Task<CorelFileResponse> AddFileAsync(string name, byte[] content);
    Task<CorelFileReplacedResponse> ReplaceFileAsync(long id, string name, byte[] content);
    Task DeleteFileAsync(long id);
    Task<CorelPageResponse> GetPageAsync(long id);
    /// <summary>An SVG packed with gzip</summary>
    Task<byte[]> GetFilePictureAsync(long id);

    Task<List<CorelTemplateResponse>> GetTemplatesAsync();
    Task<CorelTemplateResponse> SaveTemplateAsync(long? id, SaveCorelTemplateRequest request);
    Task DeleteTemplateAsync(long id);
    /// <summary>An SVG packed with gzip</summary>
    Task<byte[]> GetTemplatePictureAsync(long id);
    /// <summary>A file with made-up names, to check the template before the first order</summary>
    Task<byte[]> GetExampleAsync(long id);

    Task SetProductAsync(long productId, ProductCorelRequest request);
    Task<byte[]> ForOrderItemAsync(long orderId, long itemId);
    Task<byte[]> ForDesignAsync(long designId);
}

public class CorelService(AppDbContext db, IPrivateFiles storage, IImageService images, ILogger<CorelService> logger) : ICorelService
{
    public const string RibbonCategory = "Стрічки";
    public const int MaxFileSize = 14 * 1024 * 1024; // nginx lets 15 MB through
    private const string FileEnd = ".cdr", PictureEnd = ".svg.gz";
    /// <summary>A hundred ribbons of thousands of shapes each take a gigabyte of memory, so such files are made one after another</summary>
    private static readonly SemaphoreSlim OneAtATime = new(1);

    public async Task<List<CorelFileResponse>> GetFilesAsync() =>
        await db.CorelFiles.OrderBy(f => f.Name).Select(f => new CorelFileResponse(f.Id, f.Name, f.Size, db.CorelTemplates.Count(t => t.FileId == f.Id), f.UpdatedAt)).ToListAsync();

    public async Task<CorelFileResponse> AddFileAsync(string name, byte[] content)
    {
        var file = new CorelFile { CreatedAt = DateTime.UtcNow };
        await StoreAsync(file, name, content);
        db.CorelFiles.Add(file);
        await db.SaveChangesAsync();
        return new(file.Id, file.Name, file.Size, 0, file.UpdatedAt);
    }

    public async Task<CorelFileReplacedResponse> ReplaceFileAsync(long id, string name, byte[] content)
    {
        var file = await FindFileAsync(id);
        var old = file.StorageKey;
        var cdr = await StoreAsync(file, name, content);

        var objects = new CdrPage(cdr).Objects.ToDictionary(o => o.Id);
        var templates = await db.CorelTemplates.Where(t => t.FileId == id).OrderBy(t => t.Name).ToListAsync();
        var broken = new List<string>();
        var oldPictures = new List<string>();
        foreach (var template in templates)
        {
            var found = template.ObjectIds.Where(objects.ContainsKey).Select(i => objects[i]).ToList();
            var texts = found.SelectMany(o => o.Leaves).Where(CanChange).Select(o => o.Id).ToHashSet();
            if (found.Count < template.ObjectIds.Length || new[] { template.NameObjectId, template.ClassObjectId, template.SchoolObjectId }.OfType<long>().Any(i => !texts.Contains(i)))
                broken.Add(template.Name);
            if (found.Count == 0) continue;
            oldPictures.Add(template.StorageKey);
            template.StorageKey = await StorePictureAsync(NewKey("templates"), cdr, found);
            template.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
        await RemoveAsync([old + FileEnd, old + PictureEnd, .. oldPictures.Select(k => k + PictureEnd)]);
        return new(new(file.Id, file.Name, file.Size, templates.Count, file.UpdatedAt), broken);
    }

    public async Task DeleteFileAsync(long id)
    {
        var file = await FindFileAsync(id);
        var used = await db.CorelTemplates.CountAsync(t => t.FileId == id);
        if (used > 0) throw new ArgumentException($"З цього файлу зроблено шаблони ({used}). Спершу видаліть їх");
        file.IsDeleted = true;
        file.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await RemoveAsync([file.StorageKey + FileEnd, file.StorageKey + PictureEnd]);
    }

    public async Task<CorelPageResponse> GetPageAsync(long id)
    {
        var file = await FindFileAsync(id);
        var objects = new CdrPage(await OpenAsync(file)).Objects;
        var frame = CdrPicture.Frame(objects);
        return new(file.Id, file.Name, Round(frame.Width), Round(frame.Height), objects.ConvertAll(o =>
        {
            var texts = o.Leaves.Where(l => l.Text is not null).Select(l => new CorelTextResponse(l.Id, l.Text!.Value, CanChange(l))).ToList();
            return new CorelObjectResponse(o.Id, Round(o.Box.Left - frame.Left), Round(frame.Top - o.Box.Top), Round(o.Box.Width), Round(o.Box.Height), texts.Count > 0 ? texts : null);
        }), file.UpdatedAt);

        static double Round(double mm) => Math.Round(mm, 1);
    }

    public async Task<byte[]> GetFilePictureAsync(long id) => await ReadAsync((await FindFileAsync(id)).StorageKey + PictureEnd);

    public async Task<List<CorelTemplateResponse>> GetTemplatesAsync() => await DescribeAsync(await db.CorelTemplates.Include(t => t.File).ToListAsync());

    public async Task<CorelTemplateResponse> SaveTemplateAsync(long? id, SaveCorelTemplateRequest request)
    {
        var template = id is null ? new CorelTemplate { CreatedAt = DateTime.UtcNow } : await FindTemplateAsync(id.Value);
        var file = await db.CorelFiles.FindAsync(request.FileId) ?? throw new ArgumentException("Цього файлу Corel уже немає. Оновіть сторінку");
        var cdr = await OpenAsync(file);

        var wanted = request.ObjectIds.ToHashSet();
        var objects = new CdrPage(cdr).Objects.Where(o => wanted.Contains(o.Id)).ToList();
        if (objects.Count == 0) throw new ArgumentException("У файлі Corel немає вибраних об'єктів. Обведіть стрічку знову");
        var texts = objects.SelectMany(o => o.Leaves).ToDictionary(o => o.Id);
        foreach (var field in new[] { request.NameObjectId, request.ClassObjectId, request.SchoolObjectId }.OfType<long>())
        {
            if (!texts.TryGetValue(field, out var text)) throw new ArgumentException("Напис для заміни не входить у вибрану стрічку. Виберіть його знову");
            if (!CanChange(text)) throw new ArgumentException("Цей напис не можна міняти: він повернутий або перетворений у криві");
        }

        var old = template.StorageKey;
        template.Name = request.Name.Trim();
        template.File = file;
        template.ObjectIds = [.. objects.Select(o => o.Id)];
        (template.NameObjectId, template.ClassObjectId, template.SchoolObjectId) = (request.NameObjectId, request.ClassObjectId, request.SchoolObjectId);
        template.StorageKey = await StorePictureAsync(NewKey("templates"), cdr, objects);
        template.UpdatedAt = DateTime.UtcNow;
        if (id is null) db.CorelTemplates.Add(template);
        await db.SaveChangesAsync();
        if (old != "") await RemoveAsync([old + PictureEnd]);

        if (request.ProductIds is { } productIds) await AssignAsync(template, productIds);
        return (await DescribeAsync([template]))[0];
    }

    /// <summary>A template with a place for a name goes to orders with names. A product that has it already keeps it where it was put by hand</summary>
    private async Task AssignAsync(CorelTemplate template, List<long> productIds)
    {
        var id = template.Id;
        var products = await db.Products.IgnoreQueryFilters()
            .Where(p => productIds.Contains(p.Id) || p.CorelTemplateId == id || p.CorelNamedTemplateId == id).ToListAsync();
        foreach (var p in products)
        {
            var (has, wanted) = (p.CorelTemplateId == id || p.CorelNamedTemplateId == id, productIds.Contains(p.Id));
            if (has == wanted) continue;
            if (!wanted) Forget(p, id);
            else if (template.NameObjectId is null) p.CorelTemplateId = id;
            else p.CorelNamedTemplateId = id;
            p.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
    }

    private static void Forget(Product p, long templateId)
    {
        if (p.CorelTemplateId == templateId) p.CorelTemplateId = null;
        if (p.CorelNamedTemplateId == templateId) p.CorelNamedTemplateId = null;
    }

    public async Task DeleteTemplateAsync(long id)
    {
        var template = await FindTemplateAsync(id);
        foreach (var p in await db.Products.IgnoreQueryFilters().Where(p => p.CorelTemplateId == id || p.CorelNamedTemplateId == id).ToListAsync()) Forget(p, id);
        template.IsDeleted = true;
        template.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await RemoveAsync([template.StorageKey + PictureEnd]);
    }

    public async Task<byte[]> GetTemplatePictureAsync(long id) => await ReadAsync((await FindTemplateAsync(id)).StorageKey + PictureEnd);

    public async Task<byte[]> GetExampleAsync(long id)
    {
        var template = await FindTemplateAsync(id);
        var names = template.NameObjectId is null ? "" : "Шевченко Тарас\nКосач Лариса\nНечуй-Левицька Анастасія-Марія";
        return await FromTemplateAsync(template, RibbonPrint.Of([("11-А", names)], "Ліцей №1 м. Одеса", 1));
    }

    public async Task SetProductAsync(long productId, ProductCorelRequest request)
    {
        var product = await db.Products.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == productId) ?? throw new KeyNotFoundException($"Продукт {productId} не знайдено");
        foreach (var id in new[] { request.TemplateId, request.NamedTemplateId }.OfType<long>().Distinct())
            if (!await db.CorelTemplates.AnyAsync(t => t.Id == id)) throw new ArgumentException("Цього шаблону вже немає. Оновіть сторінку");
        (product.CorelTemplateId, product.CorelNamedTemplateId) = (request.TemplateId, request.NamedTemplateId);
        product.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    public async Task<byte[]> ForOrderItemAsync(long orderId, long itemId)
    {
        var item = await db.OrderItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId && i.OrderId == orderId)
            ?? throw new KeyNotFoundException("Цього товару в замовленні немає");
        var groups = item.NamesData?.Groups.Select(g => (g.ClassName, g.Names)) ?? [];
        var school = item.NamesData?.School is { Length: > 0 } s ? s : item.RibbonCustomization?.School;
        var ribbons = RibbonPrint.Of(groups, school, item.Quantity);
        if (item.RibbonCustomization is { } made) return await FromConstructorAsync(made.MainText, made.Font, made.EmblemKey, ribbons);

        var product = await db.Products.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(p => p.Id == item.ProductId);
        var (plain, named) = (product?.CorelTemplateId, product?.CorelNamedTemplateId);
        var id = (ribbons.Exists(r => r.Name != "") ? named ?? plain : plain ?? named)
            ?? throw new ArgumentException($"Для товару «{item.Name}» не вибрано шаблон Corel. Виберіть його на сторінці товару");
        return await FromTemplateAsync(await FindTemplateAsync(id), ribbons);
    }

    public async Task<byte[]> ForDesignAsync(long designId)
    {
        var state = (await db.SavedDesigns.AsNoTracking().FirstOrDefaultAsync(d => d.Id == designId) ?? throw new KeyNotFoundException("Цього дизайну вже немає")).State;
        return await FromConstructorAsync(state.MainText, state.Font, state.EmblemKey, RibbonPrint.Of(state.Classes.Select(c => (c.ClassName, c.Names)), state.School, 1));
    }

    private async Task<byte[]> FromTemplateAsync(CorelTemplate template, List<RibbonPrint> ribbons)
    {
        await OneAtATime.WaitAsync();
        try
        {
            var cdr = await OpenAsync(template.File);
            using var result = new MemoryStream();
            RibbonSheet.FromTemplate(cdr, template.ObjectIds, new(template.NameObjectId, template.ClassObjectId, template.SchoolObjectId), ribbons, result);
            return result.ToArray();
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private async Task<byte[]> FromConstructorAsync(string text, string fontSlug, int emblemKey, List<RibbonPrint> ribbons)
    {
        var family = await db.RibbonFonts.IgnoreQueryFilters().Where(f => f.Slug == fontSlug).OrderBy(f => f.IsDeleted).Select(f => f.FontFamily).FirstOrDefaultAsync();
        // A CSS list of fonts: 'Times New Roman', serif
        var font = (family ?? "").Split(',')[0].Trim(' ', '\'', '"') is { Length: > 0 } first ? first : "Georgia";
        var emblem = await db.RibbonEmblems.IgnoreQueryFilters().Where(e => e.SortOrder == emblemKey).OrderBy(e => e.IsDeleted).FirstOrDefaultAsync();
        var left = emblem?.SvgKeyLeft is { } l ? await images.ReadTextAsync(l) : RibbonEmblems.Svg(emblemKey);
        var right = emblem?.SvgKeyRight is { } r ? await images.ReadTextAsync(r) : RibbonEmblems.HasRight(emblemKey) ? left : null;

        using var result = new MemoryStream();
        RibbonSheet.FromDesign(new(text, font, left, right), ribbons, result);
        return result.ToArray();
    }

    /// <summary>Only one line that stands almost straight: a turned text would not find its place again</summary>
    private static bool CanChange(CdrObject o) =>
        o.Properties.Kind == CdrObject.ArtisticText && o.Text is not null && o.Matrix.AlmostStraight;

    private async Task<List<CorelTemplateResponse>> DescribeAsync(List<CorelTemplate> templates)
    {
        var products = await db.Products.IgnoreQueryFilters().AsNoTracking().Where(p => p.CorelTemplateId != null || p.CorelNamedTemplateId != null)
            .Select(p => new { p.Id, p.Name, Plain = p.CorelTemplateId, Named = p.CorelNamedTemplateId }).ToListAsync();
        // «№2» goes before «№10»
        return [.. templates.OrderBy(t => t.File.Name).ThenBy(t => int.TryParse(string.Concat(t.Name.SkipWhile(c => !char.IsAsciiDigit(c)).TakeWhile(char.IsAsciiDigit)), out var n) ? n : int.MaxValue).ThenBy(t => t.Name)
            .Select(t => new CorelTemplateResponse(t.Id, t.Name, t.FileId, t.File.Name, t.ObjectIds, t.NameObjectId, t.ClassObjectId, t.SchoolObjectId,
                [.. products.Where(p => p.Plain == t.Id || p.Named == t.Id).Select(p => new CorelTemplateProduct(p.Id, p.Name, p.Named == t.Id))], t.UpdatedAt))];
    }

    private async Task<CorelFile> FindFileAsync(long id) =>
        await db.CorelFiles.FirstOrDefaultAsync(f => f.Id == id) ?? throw new KeyNotFoundException("Цього файлу Corel уже немає");

    private async Task<CorelTemplate> FindTemplateAsync(long id) =>
        await db.CorelTemplates.Include(t => t.File).FirstOrDefaultAsync(t => t.Id == id) ?? throw new KeyNotFoundException("Цього шаблону Corel уже немає");

    private static string NewKey(string folder) => $"corel/{folder}/{Guid.NewGuid():N}";

    private async Task<CdrFile> StoreAsync(CorelFile file, string name, byte[] content)
    {
        if (content.Length > MaxFileSize) throw new ArgumentException($"Файл завеликий, можна до {MaxFileSize / 1024 / 1024} МБ");
        var cdr = CdrFile.Open(new MemoryStream(content));
        var key = await StorePictureAsync(NewKey("files"), cdr, new CdrPage(cdr).Objects);
        await storage.SaveAsync(key + FileEnd, new MemoryStream(content));
        name = Path.GetFileNameWithoutExtension(name).Trim();
        (file.Name, file.Size, file.StorageKey, file.UpdatedAt) = (name.Length > 200 ? name[..200] : name, content.Length, key, DateTime.UtcNow);
        return cdr;
    }

    private async Task<string> StorePictureAsync(string key, CdrFile cdr, List<CdrObject> objects)
    {
        var packed = new MemoryStream();
        await using (var gzip = new GZipStream(packed, CompressionLevel.Optimal, leaveOpen: true)) await gzip.WriteAsync(Encoding.UTF8.GetBytes(CdrPicture.Draw(cdr, objects)));
        packed.Position = 0;
        await storage.SaveAsync(key + PictureEnd, packed);
        return key;
    }

    private async Task<CdrFile> OpenAsync(CorelFile file) => CdrFile.Open(new MemoryStream(await ReadAsync(file.StorageKey + FileEnd)));

    private async Task<byte[]> ReadAsync(string key)
    {
        using var content = new MemoryStream();
        await storage.CopyToAsync(key, content);
        return content.ToArray();
    }

    private async Task RemoveAsync(IEnumerable<string> keys)
    {
        foreach (var key in keys)
            try
            {
                await storage.DeleteAsync(key);
            }
            catch (Exception e)
            {
                // The database no longer refers to it, so a file that stays harms nobody
                logger.LogWarning(e, "Could not delete {Key}", key);
            }
    }
}
