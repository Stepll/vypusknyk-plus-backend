using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs;
using VypusknykPlus.Application.DTOs.Products;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

public class ProductService : IProductService
{
    private readonly AppDbContext _db;
    private readonly IImageService _imageService;
    private readonly ILogger<ProductService> _logger;

    public ProductService(AppDbContext db, IImageService imageService, ILogger<ProductService> logger)
    {
        _db = db;
        _imageService = imageService;
        _logger = logger;
    }

    public async Task<PagedResponse<ProductResponse>> GetAllAsync(ProductQueryParams query)
    {
        var q = WithCategories();

        var categories = Ids(query.Category);
        var subcategories = Ids(query.Subcategory);
        if (categories.Count + subcategories.Count > 0)
        {
            var narrowed = await _db.ProductSubcategories.Where(s => subcategories.Contains(s.Id)).Select(s => s.CategoryId).Distinct().ToListAsync();
            q = q.Where(p => (categories.Contains(p.CategoryId) && !narrowed.Contains(p.CategoryId))
                || (p.SubcategoryId != null && subcategories.Contains(p.SubcategoryId.Value)));
        }

        var colors = Parts(query.Color);
        if (colors.Length > 0) q = q.Where(p => p.Color != null && colors.Contains(p.Color));
        if (query.IsNew) q = q.Where(p => p.IsNew);

        var found = await ProductSearch.FindAsync(_db.Products, query.Search);
        List<long> At(ProductSearch.Match match) => found is null ? [] : [.. found.Where(f => f.Value == match).Select(f => f.Key)];
        var (inName, inNameStem, inDetails) = (At(ProductSearch.Match.Name), At(ProductSearch.Match.NameStem), At(ProductSearch.Match.Details));
        if (found is not null)
        {
            var ids = found.Keys.ToList();
            q = q.Where(p => ids.Contains(p.Id));
        }

        // Sort
        var sorted = query.Sort?.ToLower() switch
        {
            "price-asc" => q.OrderBy(p => p.Price),
            "price-desc" => q.OrderByDescending(p => p.Price),
            "name-asc" => q.OrderBy(p => p.Name),
            // One product of every category: the most popular one
            _ when query.OnePerCategory => q.OrderBy(p => p.Availability == ProductAvailability.OutOfStock).ThenByDescending(p => p.Popular).ThenByDescending(p => p.CreatedAt),
            // What was found in the name goes before what was found in the description
            _ when found is not null => q.OrderBy(p => p.Availability == ProductAvailability.OutOfStock)
                .ThenBy(p => inName.Contains(p.Id) ? 0 : inNameStem.Contains(p.Id) ? 1 : inDetails.Contains(p.Id) ? 2 : 3)
                .ThenBy(p => p.Category.Order).ThenBy(p => p.CategoryId)
                .ThenByDescending(p => p.Popular).ThenByDescending(p => p.CreatedAt),
            // The catalog goes by the order of categories set in the admin panel, products with the most variants first
            _ => q.OrderBy(p => p.Availability == ProductAvailability.OutOfStock)
                .ThenBy(p => p.Category.Order).ThenBy(p => p.CategoryId)
                .ThenByDescending(p => p.VariantGroup == null ? 1 : _db.Products.Count(v => v.VariantGroup == p.VariantGroup))
                .ThenByDescending(p => p.Popular).ThenByDescending(p => p.CreatedAt)
        };
        q = sorted.ThenBy(p => p.Id); // equal prices must not change places between pages
        HashSet<long>? fitting = null; // the variants that the filter lets through

        if (query.OnePerCategory)
        {
            var first = (await q.Select(p => new { p.Id, p.CategoryId }).ToListAsync()).DistinctBy(p => p.CategoryId).Select(p => p.Id).ToList();
            q = q.Where(p => first.Contains(p.Id));
        }

        if (query.OnePerGroup)
        {
            var variants = await q.Where(p => p.VariantGroup != null)
                .Select(p => new { p.Id, p.VariantGroup, p.Price, p.Popular, Out = p.Availability == ProductAvailability.OutOfStock }).ToListAsync();
            // A list by price goes by the price on the card, the lowest of the group. Any other shows the popular variant or the first one added
            var first = variants.OrderBy(p => p.Out)
                .ThenBy(p => found?[p.Id])
                .ThenBy(p => query.Sort?.ToLower() is "price-asc" or "price-desc" ? p.Price : 0)
                .ThenByDescending(p => p.Popular).ThenBy(p => p.Id)
                .DistinctBy(p => p.VariantGroup).Select(p => p.Id).ToList();
            fitting = [.. variants.Select(p => p.Id)];
            q = q.Where(p => p.VariantGroup == null || first.Contains(p.Id));
        }

        var total = await q.CountAsync();

        // Pagination
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);

        // Materialize first, then project — EF Core cannot translate instance method calls to SQL
        var products = await q
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        _logger.LogInformation("Products query: category={Category}, subcategory={Subcategory}, color={Color}, search={Search}, sort={Sort}, page={Page}, total={Total}",
            query.Category, query.Subcategory, query.Color, query.Search, query.Sort, page, total);

        return new PagedResponse<ProductResponse>
        {
            Items = query.OnePerGroup || query.OnePerCategory ? await WithVariantsAsync(products, fitting) : [.. products.Select(MapToResponse)],
            Total = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<ProductResponse?> GetByIdAsync(long id)
    {
        var product = await WithCategories().Include(p => p.Images).FirstOrDefaultAsync(p => p.Id == id);
        if (product is null)
            return null;

        var response = MapToResponse(product);
        response.Images = [.. product.Images.OrderByDescending(i => i.ImageKey == product.ImageKey).ThenBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .Select(i => _imageService.GetPublicUrl(i.ImageKey)).OfType<string>()];
        if (product.VariantGroup is not null)
        {
            var group = await _db.Products.AsNoTracking().Where(p => p.VariantGroup == product.VariantGroup).ToListAsync();
            if (group.Count > 1) response.Variants = ProductVariants.Map(group, _imageService);
        }
        return response;
    }

    public async Task<List<ProductFacet>> GetFacetsAsync(string? search = null)
    {
        IQueryable<Product> products = _db.Products;
        if (await ProductSearch.FindAsync(products, search) is { } found)
        {
            var ids = found.Keys.ToList();
            products = products.Where(p => ids.Contains(p.Id));
        }
        return await products.GroupBy(p => new { p.CategoryId, p.SubcategoryId, p.Color, p.IsNew })
            .Select(g => new ProductFacet(g.Key.CategoryId, g.Key.SubcategoryId, g.Key.Color, g.Key.IsNew, g.Count())).ToListAsync();
    }

    public async Task<List<ProductResponse>> GetRelatedAsync(long id)
    {
        var product = await _db.Products.Where(p => p.Id == id).Select(p => new { p.CategoryId, p.SubcategoryId, p.VariantGroup }).FirstOrDefaultAsync();
        if (product is null) return [];

        // Products are added in groups, so the nearest ids are the most alike
        var nearest = await _db.Products.Where(p => p.CategoryId == product.CategoryId && p.Id != id && p.Availability != ProductAvailability.OutOfStock
                && (p.VariantGroup == null || p.VariantGroup != product.VariantGroup)) // variants have their own choice on the page
            .OrderBy(p => p.SubcategoryId == product.SubcategoryId ? 0 : 1).ThenBy(p => Math.Abs(p.Id - id)).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.VariantGroup }).ToListAsync();
        var ids = nearest.DistinctBy(p => p.VariantGroup ?? $"#{p.Id}").Take(4).Select(p => p.Id).ToList();
        var related = await WithCategories().Where(p => ids.Contains(p.Id)).ToListAsync();
        return await WithVariantsAsync([.. related.OrderBy(p => ids.IndexOf(p.Id))]);
    }

    /// <summary>For lists where one product stands for all its variants</summary>
    private async Task<List<ProductResponse>> WithVariantsAsync(List<Product> products, HashSet<long>? fitting = null)
    {
        var groups = products.Select(p => p.VariantGroup).OfType<string>().ToList();
        var variants = (await _db.Products.AsNoTracking().Where(p => p.VariantGroup != null && groups.Contains(p.VariantGroup))
            .OrderBy(p => p.Id).ToListAsync()).ToLookup(p => p.VariantGroup);
        return
        [
            .. products.Select(p =>
            {
                var response = MapToResponse(p);
                var group = variants[p.VariantGroup].ToList();
                if (group.Count < 2) return response;

                response.VariantCount = group.Count;
                response.VariantColors = ProductVariants.ChosenByColor(group) ? [.. group.Select(v => v.Color).OfType<string>().Distinct()] : [];
                var inStock = group.Where(v => v.Availability != ProductAvailability.OutOfStock).ToList();
                response.VariantPriceFrom = (inStock.Count > 0 ? inStock : group).Min(v => v.Price);
                // The card keeps its shape, so a wide one shows only those with a wide preview. First go the ones added after it
                response.VariantPreviews = p.ImageKey is null ? [] :
                [
                    .. inStock.Where(v => v.Id != p.Id && v.ImageKey is not null && (v.PreviewWide || !p.PreviewWide) && fitting?.Contains(v.Id) != false)
                        .OrderBy(v => v.Id < p.Id).ThenBy(v => v.Id)
                        .Select(v => new VariantPreview(v.Id, v.Name, v.Description, v.Color, _imageService.GetPublicUrl(v.ImageKey), v.PreviewWide, v.PreviewCrop)),
                ];
                return response;
            }),
        ];
    }

    private IQueryable<Product> WithCategories() => _db.Products.AsNoTracking().Include(p => p.Category).Include(p => p.Subcategory);

    private static string[] Parts(string? list) =>
        (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static List<long> Ids(string? list) =>
        [.. Parts(list).Select(part => long.TryParse(part, out var id) ? id : (long?)null).OfType<long>()];

    private ProductResponse MapToResponse(Product p) => new()
    {
        Id = p.Id,
        Name = p.Name,
        CategoryId = p.CategoryId,
        CategoryName = p.Category.Name,
        SubcategoryId = p.SubcategoryId,
        SubcategoryName = p.Subcategory?.Name,
        Color = p.Color,
        Price = p.Price,
        MinOrder = p.MinOrder,
        Popular = p.Popular,
        IsNew = p.IsNew,
        Description = p.Description,
        Tags = p.Tags,
        Attributes = p.Attributes,
        ImageUrl = _imageService.GetPublicUrl(p.ImageKey),
        PreviewWide = p.PreviewWide,
        PreviewCrop = p.PreviewCrop,
        Sku = p.Sku,
        Availability = p.Availability,
        TakesNames = RibbonPrices.TakesNames(p.Category.Name, p.Name, p.Attributes)
    };
}
