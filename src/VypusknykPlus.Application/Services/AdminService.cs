using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;
using Role = VypusknykPlus.Application.Entities.Role;

namespace VypusknykPlus.Application.Services;

public class AdminService : IAdminService
{
    private readonly AppDbContext _db;
    private readonly IImageService _imageService;
    private readonly IEmailService _emailService;
    private readonly IBackgroundTaskRunner _background;

    public AdminService(AppDbContext db, IImageService imageService, IEmailService emailService, IBackgroundTaskRunner background)
    {
        _db = db;
        _imageService = imageService;
        _emailService = emailService;
        _background = background;
    }

    public async Task<PagedResponse<AdminOrderResponse>> GetOrdersAsync(int page, int pageSize, string? status, bool awaitingPayment = false, string? source = null)
    {
        var query = _db.Orders
            .Include(o => o.Items)
            .Include(o => o.OrderStatus)
            .Include(o => o.DeliveryMethod)
            .Include(o => o.PaymentMethod)
            .Include(o => o.Promotion)
            .Include(o => o.PromoCode)
            .Include(o => o.Waybill)
            .Include(o => o.Payments)
            .Include(o => o.User)
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(o => o.OrderStatus.Name == status);
        if (!string.IsNullOrWhiteSpace(source))
            query = query.Where(o => o.Source == source);
        // Drafts are shown only to those who look for them: by status or among the orders of assistants
        if (awaitingPayment || string.IsNullOrWhiteSpace(status) && source != OrderSource.Agent)
            query = query.Confirmed(_db);

        // The same rule as OrderPayment.Required, in a form the database understands
        if (awaitingPayment)
            query = query.Where(o => !o.OrderStatus.IsFinal && o.Payments.Sum(p => p.Amount) <
                (o.PaymentMethod.Slug == PaymentMethod.Prepay50 ? Math.Ceiling(o.Total / 2)
                    : o.PaymentMethod.Slug == PaymentMethod.Prepay100 || o.PaymentMethod.Slug == PaymentMethod.Online ? o.Total : 0));

        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(o => o.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResponse<AdminOrderResponse>
        {
            Items = items.Select(MapOrder).ToList(),
            Total = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    /// <summary>
    /// Orders by status. Those with the prepayment received come first, then the oldest;
    /// finished orders are shown for two weeks after the last change, newest first.
    /// </summary>
    public async Task<List<OrderBoardColumn>> GetOrderBoardAsync()
    {
        var statuses = await _db.OrderStatuses.AsNoTracking().Where(s => !s.IsDraft).OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync();
        var since = DateTime.UtcNow.AddDays(-14);
        var orders = await _db.Orders.AsNoTracking().Confirmed(_db)
            .Where(o => !o.OrderStatus.IsFinal || o.UpdatedAt >= since)
            .Select(o => new
            {
                o.StatusId,
                o.UpdatedAt,
                PaymentSlug = o.PaymentMethod.Slug,
                Card = new OrderBoardCard
                {
                    Id = o.Id,
                    OrderNumber = o.OrderNumber,
                    CreatedAt = o.CreatedAt,
                    CustomerName = o.Recipient.FullName,
                    City = o.Delivery.City,
                    DeliveryMethodName = o.DeliveryMethod.Name,
                    Total = o.Total,
                    PaidAmount = o.Payments.Sum(p => p.Amount),
                    Comment = o.Comment,
                    HasEmail = (o.Email != null && o.Email != "") || (o.User != null && o.User.Email != null && o.User.Email != ""),
                    HasParcel = o.Waybill != null || o.TrackingNumber != null,
                    Pickup = o.DeliveryMethod.Slug == Pickup.Slug,
                    Items = o.Items.OrderBy(i => i.Id).Select(i => new OrderBoardItem { Name = i.Name, Quantity = i.Quantity }).ToList(),
                },
            })
            .ToListAsync();
        foreach (var o in orders) o.Card.RequiredPrepayment = OrderPayment.Required(o.PaymentSlug, o.Card.Total);

        var byStatus = orders.ToLookup(o => o.StatusId);
        return statuses
            .Where(s => s.IsActive || byStatus.Contains(s.Id)) // a hidden status must not hide its orders
            .Select(s => new OrderBoardColumn
            {
                Id = s.Id,
                Name = s.Name,
                Color = s.Color,
                IsFinal = s.IsFinal,
                Orders = (s.IsFinal
                    ? byStatus[s.Id].OrderByDescending(o => o.UpdatedAt)
                    : byStatus[s.Id].OrderBy(o => o.Card.PaidAmount > 0 && o.Card.PaidAmount >= o.Card.RequiredPrepayment ? 0 : 1)
                        .ThenBy(o => o.Card.CreatedAt).ThenBy(o => o.Card.Id))
                    .Select(o => o.Card).ToList(),
            })
            .ToList();
    }

    public async Task<AdminOrderResponse?> GetOrderAsync(long id)
    {
        var order = await _db.Orders
            .Include(o => o.Items)
            .Include(o => o.OrderStatus)
            .Include(o => o.DeliveryMethod)
            .Include(o => o.PaymentMethod)
            .Include(o => o.Promotion)
            .Include(o => o.PromoCode)
            .Include(o => o.Waybill)
            .Include(o => o.CustomerEmails)
            .Include(o => o.Payments)
            .Include(o => o.User)
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == id);

        if (order is null) return null;

        var ids = order.Items.Select(i => i.ProductId).OfType<long>().Distinct().ToList();
        var products = await _db.Products.IgnoreQueryFilters().AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        Product? ProductOf(long? productId) => productId is { } key ? products.GetValueOrDefault(key) : null;

        var response = MapOrder(order);
        response.Parcel = ParcelEstimate.Of([.. order.Items.Select(i => (i.Name, ProductOf(i.ProductId), i.Quantity))]);
        var ribbons = await _db.ProductCategories.Where(c => c.Name == CorelService.RibbonCategory).Select(c => c.Id).ToListAsync();
        foreach (var item in response.Items)
        {
            var product = ProductOf(item.ProductId);
            item.Sku = product?.Sku;
            item.HasCorel = item.RibbonCustomization is not null || product is { CorelTemplateId: not null } or { CorelNamedTemplateId: not null } ? true
                : product is not null && ribbons.Contains(product.CategoryId) ? false : null;
        }
        return response;
    }

    public async Task UpdateOrderStatusAsync(long id, string status, string? adminName = null)
    {
        var orderStatus = await _db.OrderStatuses.FirstOrDefaultAsync(s => s.Name == status)
            ?? throw new ArgumentException($"Невідомий статус: {status}");
        if (orderStatus.IsDraft) throw new ArgumentException("Підтверджене замовлення не можна повернути в чернетки");
        await _db.EnsureConfirmedAsync(id);

        var order = await _db.Orders
            .Include(o => o.DeliveryMethod)
            .Include(o => o.PaymentMethod)
            .Include(o => o.User)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new KeyNotFoundException($"Замовлення {id} не знайдено");

        var previousStatus = await _db.OrderStatuses
            .Where(s => s.Id == order.StatusId)
            .Select(s => s.Name)
            .FirstOrDefaultAsync() ?? "";

        order.StatusId = orderStatus.Id;
        order.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        var context = new Dictionary<string, string>
        {
            ["orderNumber"] = order.OrderNumber,
            ["statusName"] = orderStatus.Name,
            ["previousStatus"] = previousStatus,
            ["customerName"] = order.Recipient.FullName,
            ["customerPhone"] = order.Recipient.Phone ?? "",
            ["customerEmail"] = order.User?.Email ?? order.Email ?? "",
            ["total"] = order.Total.ToString("F2"),
            ["deliveryCity"] = order.Delivery.City ?? "",
            ["deliveryMethod"] = order.DeliveryMethod?.Name ?? "",
            ["adminName"] = adminName ?? "",
        };

        var (orderId, orderNumber, statusName) = (order.Id, order.OrderNumber, orderStatus.Name);
        _ = _background.Run("order status notification", sp => sp.GetRequiredService<INotificationService>()
            .OnOrderStatusChangedAsync(orderId, orderNumber, statusName, context));
        if (statusName != previousStatus)
            _ = _background.Run("order status email", sp => sp.GetRequiredService<ICustomerNotifier>().StatusChangedAsync(orderId, statusName));
    }

    /// <summary>Saves the parcel number, moves the order to "Відправлено" and lets the buyer know.</summary>
    public async Task SetTrackingNumberAsync(long id, string? number, string? adminName = null)
    {
        var order = await _db.Orders.Include(o => o.DeliveryMethod).Include(o => o.OrderStatus).FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new KeyNotFoundException($"Замовлення {id} не знайдено");
        await _db.EnsureConfirmedAsync(id);
        if (order.DeliveryMethod.Slug == "nova-poshta")
            throw new ArgumentException("Для Нової Пошти створіть накладну, номер зʼявиться сам");
        if (Pickup.Is(order)) throw new ArgumentException("Покупець забирає замовлення сам, посилки немає");

        var clean = Regex.Replace(number ?? "", @"\s", "").ToUpperInvariant();
        if (clean != "" && !Regex.IsMatch(clean, "^([0-9]{13}|[A-Z]{2}[0-9]{9}[A-Z]{2})$"))
            throw new ArgumentException("Номер посилки Укрпошти має 13 цифр");

        order.TrackingNumber = clean == "" ? null : clean;
        order.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        if (clean == "" || order.OrderStatus.IsFinal) return;

        var shipped = await _db.OrderStatuses.AsNoTracking().FirstOrDefaultAsync(s => s.Name == CustomerNotifier.ShippedStatus);
        if (shipped is not null && order.OrderStatus.SortOrder < shipped.SortOrder)
            await UpdateOrderStatusAsync(id, shipped.Name, adminName); // also writes to the buyer
        else
            _ = _background.Run("tracking number email",
                sp => sp.GetRequiredService<ICustomerNotifier>().StatusChangedAsync(id, CustomerNotifier.ShippedStatus));
    }

    private IQueryable<Product> FilterProducts(bool? hidden, string? search, bool withRemoved)
    {
        var query = _db.Products.IgnoreQueryFilters().AsNoTracking();
        if (!withRemoved) query = query.Where(p => !p.IsRemoved);
        if (hidden is { } only) query = query.Where(p => p.IsDeleted == only);
        foreach (var word in (search ?? "").ToLower().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(10))
        {
            long? id = long.TryParse(word, out var number) ? number : null;
            query = query.Where(p => p.Id == id || p.Name.ToLower().Contains(word) || p.Sku != null && p.Sku.ToLower().Contains(word));
        }
        return query;
    }

    // The product itself may be out of the filter: it is only the place in the list to look from
    public async Task<ProductNeighborsResponse> GetProductNeighborsAsync(long id, bool? hidden = null, string? search = null, bool withRemoved = false)
    {
        var query = FilterProducts(hidden, search, withRemoved);
        return new(
            await query.Where(p => p.Id < id).MaxAsync(p => (long?)p.Id),
            await query.Where(p => p.Id > id).MinAsync(p => (long?)p.Id));
    }

    public async Task<PagedResponse<AdminProductResponse>> GetProductsAsync(int page, int pageSize, bool? hidden = null, string? search = null, bool withRemoved = false)
    {
        var query = FilterProducts(hidden, search, withRemoved)
            .Include(p => p.Category)
            .Include(p => p.Subcategory);

        var total = await query.CountAsync();
        var items = await query
            .OrderBy(p => p.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResponse<AdminProductResponse>
        {
            Items = items.Select(p => new AdminProductResponse
            {
                Id = p.Id,
                Name = p.Name,
                Description = p.Description,
                Price = p.Price,
                CategoryId = p.CategoryId,
                CategoryName = p.Category.Name,
                SubcategoryId = p.SubcategoryId,
                SubcategoryName = p.Subcategory?.Name,
                ImageUrl = _imageService.GetPublicUrl(p.ImageKey),
                IsDeleted = p.IsDeleted,
                IsRemoved = p.IsRemoved,
                Sku = p.Sku,
                Availability = p.Availability,
                VariantGroup = p.VariantGroup,
            }).ToList(),
            Total = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<AdminProductDetailResponse?> GetProductAsync(long id)
    {
        var p = await _db.Products
            .IgnoreQueryFilters()
            .Include(p => p.Category)
            .Include(p => p.Subcategory)
            .Include(p => p.Images.OrderBy(i => i.CreatedAt))
            .FirstOrDefaultAsync(p => p.Id == id);
        return p is null ? null : await WithVariantsAsync(p);
    }

    public async Task<List<ProductAttributeSetResponse>> GetProductAttributeSetsAsync() =>
        (await _db.ProductCategories.OrderBy(c => c.Order).Select(c => new { c.Id, c.Name }).ToListAsync())
            .ConvertAll(c => new ProductAttributeSetResponse(c.Id, ProductAttributeSets.For(c.Name)));

    public async Task<AdminProductDetailResponse> CreateProductAsync(SaveProductRequest request)
    {
        await CheckCategoryAsync(request);
        await CheckSkuAsync(request, null);
        var product = new Product { CreatedAt = DateTime.UtcNow };
        Apply(product, request);

        _db.Products.Add(product);
        await _db.SaveChangesAsync();

        await _db.Entry(product).Reference(p => p.Category).LoadAsync();
        if (product.SubcategoryId.HasValue)
            await _db.Entry(product).Reference(p => p.Subcategory).LoadAsync();

        return await WithVariantsAsync(product);
    }

    public async Task<AdminProductDetailResponse> UpdateProductAsync(long id, SaveProductRequest request)
    {
        var product = await _db.Products
            .IgnoreQueryFilters()
            .Include(p => p.Category)
            .Include(p => p.Subcategory)
            .FirstOrDefaultAsync(p => p.Id == id)
            ?? throw new KeyNotFoundException($"Продукт {id} не знайдено");

        await CheckCategoryAsync(request);
        await CheckSkuAsync(request, id);
        Apply(product, request);
        await _db.SaveChangesAsync();

        await _db.Entry(product).Reference(p => p.Category).LoadAsync();
        if (product.SubcategoryId.HasValue)
            await _db.Entry(product).Reference(p => p.Subcategory).LoadAsync();

        return await WithVariantsAsync(product);
    }

    private async Task CheckCategoryAsync(SaveProductRequest request)
    {
        if (!await _db.ProductCategories.AnyAsync(c => c.Id == request.CategoryId))
            throw new ArgumentException("Такої категорії немає");
        if (request.SubcategoryId is { } id && !await _db.ProductSubcategories.AnyAsync(s => s.Id == id && s.CategoryId == request.CategoryId))
            throw new ArgumentException("Такої підкатегорії в цій категорії немає");
    }

    private async Task CheckSkuAsync(SaveProductRequest request, long? productId)
    {
        if (OneLine(request.Sku)?.ToLower() is not { } sku) return;
        var other = await _db.Products.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(p => p.Id != productId && p.Sku != null && p.Sku.ToLower() == sku);
        if (other is not null) throw new ArgumentException($"Артикул «{other.Sku}» уже має {(other.IsRemoved ? "видалений товар" : "товар")} «{other.Name}» (ID {other.Id})");
    }

    private static string? OneLine(string? text) =>
        string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is { Length: > 0 } clean ? clean : null;

    internal static void Apply(Product product, SaveProductRequest request)
    {
        product.Name = request.Name;
        product.Description = request.Description;
        product.Price = request.Price;
        product.MinOrder = request.MinOrder;
        product.CategoryId = request.CategoryId;
        product.SubcategoryId = request.SubcategoryId;
        product.Color = string.IsNullOrWhiteSpace(request.Color) ? null : request.Color;
        product.Tags = request.Tags;
        if (request.Attributes is not null) product.Attributes = ProductAttribute.Clean(request.Attributes);
        product.Popular = request.Popular;
        product.IsNew = request.IsNew;
        product.IsDeleted = request.IsDeleted;
        product.IsRemoved = request.IsDeleted && (request.IsRemoved ?? product.IsRemoved);
        if (request.Sku is not null) product.Sku = OneLine(request.Sku);
        if (request.Availability is not null) product.Availability = request.Availability;
        if (request.VariantGroup is not null) product.VariantGroup = OneLine(request.VariantGroup);
        if (request.Package is { } package)
            (product.WeightGrams, product.PackageLengthCm, product.PackageWidthCm, product.PackageHeightCm) = (package.WeightGrams, package.LengthCm, package.WidthCm, package.HeightCm);
        product.UpdatedAt = DateTime.UtcNow;
    }

    public async Task DeleteProductAsync(long id)
    {
        if (!await _db.Products.IgnoreQueryFilters().AnyAsync(p => p.Id == id)) throw new KeyNotFoundException($"Продукт {id} не знайдено");
        await SetProductsStatusAsync([id], hidden: true, removed: true);
    }

    public async Task<int> SetProductsStatusAsync(List<long> ids, bool hidden, bool removed = false)
    {
        removed = hidden && removed;
        // Loaded and saved, not updated with one query: this way each product gets its line in the history
        var products = await _db.Products.IgnoreQueryFilters().Where(p => ids.Contains(p.Id) && (p.IsDeleted != hidden || p.IsRemoved != removed)).ToListAsync();
        foreach (var product in products)
        {
            product.IsDeleted = hidden;
            product.IsRemoved = removed;
            product.UpdatedAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync();
        return products.Count;
    }

    public async Task<AdminProductDetailResponse> UploadProductImageAsync(long productId, Stream stream, string contentType, string? source = null)
    {
        var product = await _db.Products
            .IgnoreQueryFilters()
            .Include(p => p.Images)
            .FirstOrDefaultAsync(p => p.Id == productId)
            ?? throw new KeyNotFoundException($"Продукт {productId} не знайдено");

        // The same table loaded twice must not add its photos again
        if (source is not null && product.Images.Any(i => source.Equals(i.Source, StringComparison.OrdinalIgnoreCase)))
            return await LoadProductDetailAsync(productId);

        var extension = contentType switch
        {
            "image/jpeg" => "jpg",
            "image/png"  => "png",
            "image/webp" => "webp",
            _            => "jpg"
        };
        var objectKey = $"products/{productId}/{Guid.NewGuid():N}.{extension}";
        await _imageService.UploadAsync(objectKey, stream, contentType);

        var isFirst = !product.Images.Any();
        var image = new ProductImage
        {
            ProductId = productId,
            ImageKey = objectKey,
            Source = source is { Length: > 1000 } ? null : source,
            IsPreview = isFirst,
            CreatedAt = DateTime.UtcNow,
        };
        _db.ProductImages.Add(image);

        if (isFirst)
        {
            product.ImageKey = objectKey;
            product.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();
        return await LoadProductDetailAsync(productId);
    }

    public async Task<AdminProductDetailResponse> DeleteProductImageAsync(long productId, long imageId)
    {
        var product = await _db.Products
            .IgnoreQueryFilters()
            .Include(p => p.Images)
            .FirstOrDefaultAsync(p => p.Id == productId)
            ?? throw new KeyNotFoundException($"Продукт {productId} не знайдено");

        var image = product.Images.FirstOrDefault(i => i.Id == imageId)
            ?? throw new KeyNotFoundException($"Зображення {imageId} не знайдено");

        await _imageService.DeleteAsync(image.ImageKey);
        _db.ProductImages.Remove(image);

        if (image.IsPreview)
        {
            product.PreviewCrop = null;
            var next = product.Images
                .Where(i => i.Id != imageId)
                .OrderBy(i => i.CreatedAt)
                .FirstOrDefault();

            if (next is not null)
            {
                next.IsPreview = true;
                product.ImageKey = next.ImageKey;
            }
            else
            {
                product.ImageKey = null;
            }
            product.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();
        return await LoadProductDetailAsync(productId);
    }

    public async Task<AdminProductDetailResponse> SetPreviewImageAsync(long productId, long imageId)
    {
        var product = await _db.Products
            .IgnoreQueryFilters()
            .Include(p => p.Images)
            .FirstOrDefaultAsync(p => p.Id == productId)
            ?? throw new KeyNotFoundException($"Продукт {productId} не знайдено");

        var target = product.Images.FirstOrDefault(i => i.Id == imageId)
            ?? throw new KeyNotFoundException($"Зображення {imageId} не знайдено");

        foreach (var img in product.Images)
            img.IsPreview = img.Id == imageId;

        if (product.ImageKey != target.ImageKey) product.PreviewCrop = null;
        product.ImageKey = target.ImageKey;
        product.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        return await LoadProductDetailAsync(productId);
    }

    public async Task<AdminProductDetailResponse> SetProductPreviewAsync(long productId, ProductPreviewRequest request)
    {
        var product = await _db.Products.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == productId)
            ?? throw new KeyNotFoundException($"Продукт {productId} не знайдено");
        if (request.Crop is not null && product.ImageKey is null)
            throw new ArgumentException("Спочатку додайте фото");

        product.PreviewWide = request.Wide!.Value;
        product.PreviewCrop = request.Crop;
        product.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        return await LoadProductDetailAsync(productId);
    }

    public async Task<AdminProductDetailResponse> SetProductVariantsAsync(long productId, ProductVariantsRequest request)
    {
        var ids = request.ProductIds.Append(productId).Distinct().ToList();
        var chosen = await _db.Products.IgnoreQueryFilters().Where(p => ids.Contains(p.Id)).ToListAsync();
        var product = chosen.Find(p => p.Id == productId) ?? throw new KeyNotFoundException($"Продукт {productId} не знайдено");
        if (chosen.Count < ids.Count) throw new ArgumentException("Деяких вибраних товарів уже немає. Оновіть сторінку");

        var alone = ids.Count == 1;
        var group = alone ? null : product.VariantGroup ?? await FreeGroupNameAsync(productId);
        var former = chosen.Select(p => p.VariantGroup).OfType<string>().Distinct().ToList();
        var others = await _db.Products.IgnoreQueryFilters().Where(p => p.VariantGroup != null && former.Contains(p.VariantGroup) && !ids.Contains(p.Id)).ToListAsync();

        void Move(Product p, string? to)
        {
            if (p.VariantGroup == to) return;
            p.VariantGroup = to;
            p.UpdatedAt = DateTime.UtcNow;
        }
        foreach (var p in chosen) Move(p, group);
        // Out go those that are not on the list, and the last one left in a group: it has nothing to choose from
        foreach (var rest in others.GroupBy(p => p.VariantGroup).ToList())
            if (rest.Key == group || rest.Count() == 1)
                foreach (var p in rest) Move(p, null);

        await _db.SaveChangesAsync();
        return await LoadProductDetailAsync(productId);
    }

    private async Task<string> FreeGroupNameAsync(long productId)
    {
        for (var i = 1; ; i++)
        {
            var name = i == 1 ? $"Група {productId}" : $"Група {productId}-{i}";
            if (!await _db.Products.IgnoreQueryFilters().AnyAsync(p => p.VariantGroup == name)) return name;
        }
    }

    private async Task<AdminProductDetailResponse> LoadProductDetailAsync(long productId)
    {
        var p = await _db.Products
            .IgnoreQueryFilters()
            .Include(p => p.Category)
            .Include(p => p.Subcategory)
            .Include(p => p.Images.OrderBy(i => i.CreatedAt))
            .FirstAsync(p => p.Id == productId);
        return await WithVariantsAsync(p);
    }

    private async Task<AdminProductDetailResponse> WithVariantsAsync(Product product)
    {
        var response = MapProductDetail(product);
        if (product.VariantGroup is not null)
            response.Variants = ProductVariants.Map(await _db.Products.IgnoreQueryFilters().AsNoTracking().Where(p => p.VariantGroup == product.VariantGroup).ToListAsync(), _imageService);
        return response;
    }

    public async Task<PagedResponse<AdminUserResponse>> GetUsersAsync(int page, int pageSize)
    {
        var total = await _db.Users.CountAsync();
        var items = await _db.Users
            .AsNoTracking()
            .OrderByDescending(u => u.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(u => new AdminUserResponse
            {
                Id = u.Id,
                IsGuest = u.IsGuest,
                Email = u.Email,
                IsEmailVerified = u.IsEmailVerified,
                FullName = u.FullName,
                IsNameVerified = u.IsNameVerified,
                Phone = u.Phone,
                IsPhoneVerified = u.IsPhoneVerified,
                CreatedAt = u.CreatedAt,
                OrdersCount = u.Orders.Count,
                HasGoogleId = u.GoogleId != null,
            })
            .ToListAsync();

        return new PagedResponse<AdminUserResponse>
        {
            Items = items,
            Total = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<AdminUserDetailResponse?> GetUserAsync(long id)
    {
        var user = await _db.Users
            .AsNoTracking()
            .Include(u => u.Orders)
                .ThenInclude(o => o.Items)
            .Include(u => u.Orders)
                .ThenInclude(o => o.OrderStatus)
            .Include(u => u.Orders)
                .ThenInclude(o => o.DeliveryMethod)
            .Include(u => u.Orders)
                .ThenInclude(o => o.PaymentMethod)
            .Include(u => u.SavedDesigns)
            .FirstOrDefaultAsync(u => u.Id == id);

        if (user is null) return null;

        return new AdminUserDetailResponse
        {
            Id = user.Id,
            IsGuest = user.IsGuest,
            Email = user.Email,
            IsEmailVerified = user.IsEmailVerified,
            FullName = user.FullName,
            IsNameVerified = user.IsNameVerified,
            Phone = user.Phone,
            IsPhoneVerified = user.IsPhoneVerified,
            CreatedAt = user.CreatedAt,
            HasGoogleId = user.GoogleId != null,
            Orders = user.Orders
                .OrderByDescending(o => o.CreatedAt)
                .Select(o => new AdminUserOrderSummary
                {
                    Id = o.Id,
                    OrderNumber = o.OrderNumber,
                    Status = o.OrderStatus?.Name ?? string.Empty,
                    Total = o.Total,
                    ItemsCount = o.Items.Count,
                    CreatedAt = o.CreatedAt,
                }).ToList(),
            SavedDesigns = user.SavedDesigns
                .Where(d => !d.IsDeleted)
                .OrderByDescending(d => d.SavedAt)
                .Select(d => new AdminUserSavedDesign
                {
                    Id = d.Id,
                    DesignName = d.DesignName,
                    SavedAt = d.SavedAt,
                }).ToList(),
        };
    }

    public async Task<AdminUserDetailResponse?> PatchUserInfoAsync(long id, PatchUserInfoRequest request)
    {
        var user = await _db.Users.FindAsync(id);
        if (user is null) return null;

        if (request.FullName is not null)
        {
            if (string.IsNullOrWhiteSpace(request.FullName)) throw new ArgumentException("Ім'я не може бути порожнім");
            user.FullName = request.FullName.Trim();
        }

        if (request.Phone is not null)
        {
            var phone = PhoneNumber.Normalize(request.Phone);
            var owner = phone is null
                ? null
                : await _db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Phone == phone && u.Id != id);
            if (owner is not null)
                throw new ArgumentException($"Цей номер уже має {(owner.IsGuest ? "гість" : "користувач")} {owner.FullName} (ID {owner.Id})");
            user.Phone = phone;
        }

        await _db.SaveChangesAsync();

        return await GetUserAsync(id);
    }

    public async Task<AdminUserDetailResponse?> PatchUserVerificationAsync(long id, PatchUserVerificationRequest request)
    {
        var user = await _db.Users.FindAsync(id);
        if (user is null) return null;

        if (request.IsEmailVerified.HasValue) user.IsEmailVerified = request.IsEmailVerified.Value;
        if (request.IsNameVerified.HasValue) user.IsNameVerified = request.IsNameVerified.Value;
        if (request.IsPhoneVerified.HasValue) user.IsPhoneVerified = request.IsPhoneVerified.Value;
        await _db.SaveChangesAsync();

        return await GetUserAsync(id);
    }

    public async Task SendUserEmailAsync(long id, string subject, string body)
    {
        var user = await _db.Users.FindAsync(id);
        if (user?.Email is null) return;

        var html = $"""
            <div style="font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto;">
                <h2 style="color: #e91e8c;">Випускник+</h2>
                <p>{EmailService.Greeting(user.FullName)}</p>
                {WebUtility.HtmlEncode(body).Replace("\n", "<br/>")}
                <p style="color: #666; font-size: 14px; margin-top: 30px;">
                    З повагою,<br/>Команда Випускник+
                </p>
            </div>
            """;

        await _emailService.SendRawEmailAsync(user.Email, subject, html);
    }

    public async Task SendUserActivationEmailAsync(long id)
    {
        var user = await _db.Users.FindAsync(id);
        if (user is null || user.Email is null) return;

        var oldTokens = await _db.EmailVerificationTokens
            .Where(t => t.UserId == id && !t.IsUsed)
            .ToListAsync();
        foreach (var t in oldTokens)
            t.IsUsed = true;

        var bytes = RandomNumberGenerator.GetBytes(64);
        var token = new EmailVerificationToken
        {
            Token = Convert.ToBase64String(bytes),
            ExpiresAt = DateTime.UtcNow.AddHours(24),
            CreatedAt = DateTime.UtcNow,
            UserId = id
        };

        _db.EmailVerificationTokens.Add(token);
        await _db.SaveChangesAsync();

        await _emailService.SendActivationEmailAsync(user.Email, user.FullName, token.Token);
    }

    public async Task<AdminAdminDetailResponse?> GetAdminDetailAsync(long id)
    {
        var admin = await _db.Admins
            .IgnoreQueryFilters()
            .Include(a => a.Role)
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == id);

        return admin is null ? null : new AdminAdminDetailResponse
        {
            Id = admin.Id,
            Email = admin.Email,
            FullName = admin.FullName,
            CreatedAt = admin.CreatedAt,
            LastLoginAt = admin.LastLoginAt,
            IsDeleted = admin.IsDeleted,
            Role = MapRoleInfo(admin.Role),
        };
    }

    public async Task<AdminAdminDetailResponse> CreateAdminAsync(CreateAdminRequest request)
    {
        var lower = request.Email.ToLowerInvariant();
        if (await _db.Admins.AnyAsync(a => a.Email.ToLower() == lower)) throw new ArgumentException("Адмін із таким email уже є");

        var admin = new Entities.Admin
        {
            Email = request.Email,
            FullName = request.FullName,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
            RoleId = request.RoleId,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };

        _db.Admins.Add(admin);
        await _db.SaveChangesAsync();

        var role = request.RoleId.HasValue
            ? await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == request.RoleId)
            : null;

        return new AdminAdminDetailResponse
        {
            Id = admin.Id,
            Email = admin.Email,
            FullName = admin.FullName,
            CreatedAt = admin.CreatedAt,
            LastLoginAt = null,
            Role = MapRoleInfo(role),
        };
    }

    public async Task DeleteAdminAsync(long id)
    {
        var admin = await _db.Admins.IgnoreQueryFilters().FirstOrDefaultAsync(a => a.Id == id)
            ?? throw new KeyNotFoundException($"Адміна {id} не знайдено");

        admin.IsDeleted = true;
        admin.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    public async Task ChangeAdminPasswordAsync(long id, string newPassword)
    {
        var admin = await _db.Admins.IgnoreQueryFilters().FirstOrDefaultAsync(a => a.Id == id)
            ?? throw new KeyNotFoundException($"Адміна {id} не знайдено");

        admin.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        admin.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    public async Task<AdminAdminDetailResponse> ChangeAdminRoleAsync(long id, long? roleId)
    {
        var admin = await _db.Admins
            .IgnoreQueryFilters()
            .Include(a => a.Role)
            .FirstOrDefaultAsync(a => a.Id == id)
            ?? throw new KeyNotFoundException($"Адміна {id} не знайдено");

        admin.RoleId = roleId;
        admin.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        var role = roleId.HasValue
            ? await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roleId)
            : null;

        return new AdminAdminDetailResponse
        {
            Id = admin.Id,
            Email = admin.Email,
            FullName = admin.FullName,
            CreatedAt = admin.CreatedAt,
            LastLoginAt = admin.LastLoginAt,
            IsDeleted = admin.IsDeleted,
            Role = MapRoleInfo(role),
        };
    }

    public async Task<PagedResponse<AdminSavedDesignResponse>> GetSavedDesignsAsync(int page, int pageSize)
    {
        var query = _db.SavedDesigns
            .IgnoreQueryFilters()
            .Include(d => d.User)
            .Where(d => !d.IsDeleted)
            .AsNoTracking();

        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(d => d.SavedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(d => new AdminSavedDesignResponse
            {
                Id = d.Id,
                DesignName = d.DesignName,
                SavedAt = d.SavedAt,
                UserId = d.UserId,
                UserFullName = d.User.FullName,
                UserEmail = d.User.Email,
                State = d.State,
            })
            .ToListAsync();

        return new PagedResponse<AdminSavedDesignResponse>
        {
            Items = items,
            Total = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<AdminSavedDesignDetailResponse?> GetSavedDesignAsync(long id)
    {
        var d = await _db.SavedDesigns
            .IgnoreQueryFilters()
            .Include(d => d.User)
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == id && !d.IsDeleted);

        if (d is null) return null;

        return new AdminSavedDesignDetailResponse
        {
            Id = d.Id,
            DesignName = d.DesignName,
            SavedAt = d.SavedAt,
            UserId = d.UserId,
            UserFullName = d.User.FullName,
            UserEmail = d.User.Email,
            State = d.State,
        };
    }

    public async Task DeleteSavedDesignAsync(long id)
    {
        var design = await _db.SavedDesigns
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(d => d.Id == id && !d.IsDeleted);

        if (design is null)
            throw new KeyNotFoundException("Дизайн не знайдено");

        design.IsDeleted = true;
        design.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    public async Task<PagedResponse<AdminAdminResponse>> GetAdminsAsync(int page, int pageSize)
    {
        var query = _db.Admins.IgnoreQueryFilters().Include(a => a.Role).AsNoTracking();

        var total = await query.CountAsync();
        var items = await query
            .OrderBy(a => a.IsDeleted).ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();
        var ids = items.Select(a => a.Id).ToList();
        var protectedIds = await _db.AdminSecurities.Where(x => ids.Contains(x.AdminId) && x.IsEnabled).Select(x => x.AdminId).ToListAsync();

        return new PagedResponse<AdminAdminResponse>
        {
            Items = items.Select(a => new AdminAdminResponse
            {
                Id = a.Id,
                Email = a.Email,
                FullName = a.FullName,
                CreatedAt = a.CreatedAt,
                LastLoginAt = a.LastLoginAt,
                IsDeleted = a.IsDeleted,
                TwoFactorEnabled = protectedIds.Contains(a.Id),
                Role = MapRoleInfo(a.Role),
            }).ToList(),
            Total = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    private AdminProductDetailResponse MapProductDetail(Product p) => new()
    {
        Id = p.Id,
        Name = p.Name,
        Description = p.Description,
        Price = p.Price,
        MinOrder = p.MinOrder,
        CategoryId = p.CategoryId,
        CategoryName = p.Category.Name,
        SubcategoryId = p.SubcategoryId,
        SubcategoryName = p.Subcategory?.Name,
        Color = p.Color,
        Tags = p.Tags,
        Attributes = p.Attributes,
        Popular = p.Popular,
        IsNew = p.IsNew,
        ImageUrl = _imageService.GetPublicUrl(p.ImageKey),
        PreviewWide = p.PreviewWide,
        PreviewCrop = p.PreviewCrop,
        Sku = p.Sku,
        Availability = p.Availability,
        VariantGroup = p.VariantGroup,
        Package = new() { WeightGrams = p.WeightGrams, LengthCm = p.PackageLengthCm, WidthCm = p.PackageWidthCm, HeightCm = p.PackageHeightCm },
        IsDeleted = p.IsDeleted,
        CorelTemplateId = p.CorelTemplateId,
        CorelNamedTemplateId = p.CorelNamedTemplateId,
        IsRemoved = p.IsRemoved,
        CreatedAt = p.CreatedAt,
        UpdatedAt = p.UpdatedAt,
        Images = p.Images.Select(i => new ProductImageResponse
        {
            Id = i.Id,
            ImageUrl = _imageService.GetPublicUrl(i.ImageKey)!,
            IsPreview = i.IsPreview,
        }).ToList(),
    };

    private static RoleInfo? MapRoleInfo(Role? r) => r is null ? null : new RoleInfo
    {
        Id = r.Id,
        Name = r.Name,
        Color = r.Color,
        IsSuperAdmin = r.IsSuperAdmin,
        Pages = r.Pages,
    };

    private static AdminOrderResponse MapOrder(Order o) => new()
    {
        Id = o.Id,
        OrderNumber = o.OrderNumber,
        CreatedAt = o.CreatedAt,
        Status = o.OrderStatus?.Name ?? string.Empty,
        Source = o.Source,
        Channel = o.Channel,
        FromAd = o.AdClick is not null,
        IsDraft = o.OrderStatus?.IsDraft ?? false,
        Total = o.Total,
        FreeDelivery = o.FreeDelivery,
        IsAnonymous = o.IsAnonymous,
        UserId = o.UserId,
        Email = o.ContactEmail,
        Comment = o.Comment,
        Payment = o.PaymentMethod?.Slug ?? string.Empty,
        PaymentMethodName = o.PaymentMethod?.Name ?? string.Empty,
        Recipient = new AdminRecipientResponse
        {
            FullName = o.Recipient.FullName,
            Phone = o.Recipient.Phone,
        },
        Delivery = new AdminDeliveryResponse
        {
            Method = o.DeliveryMethod?.Slug ?? string.Empty,
            MethodName = o.DeliveryMethod?.Name ?? string.Empty,
            City = o.Delivery.City,
            Warehouse = o.Delivery.Warehouse,
            PostalCode = o.Delivery.PostalCode,
            CityRef = o.Delivery.CityRef,
            WarehouseRef = o.Delivery.WarehouseRef,
        },
        Waybill = WaybillService.Map(o.Waybill),
        TrackingNumber = o.TrackingNumber,
        RequiredPrepayment = OrderPayment.Required(o.PaymentMethod?.Slug, o.Total),
        PaidAmount = o.Payments.Sum(p => p.Amount),
        Payments = o.Payments.OrderBy(p => p.PaidOn).ThenBy(p => p.Id).Select(OrderPaymentService.Map).ToList(),
        CustomerEmails = o.CustomerEmails.OrderBy(e => e.SentAt)
            .Select(e => new CustomerEmailResponse { Kind = e.Kind, SentAt = e.SentAt }).ToList(),
        Items = o.Items.Select(i => new AdminOrderItemResponse
        {
            Id = i.Id,
            Name = i.Name,
            ProductId = i.ProductId,
            Quantity = i.Quantity,
            Price = i.Price,
            NamesData = i.NamesData,
            RibbonCustomization = i.RibbonCustomization,
            BadgeCustomization = i.BadgeCustomization,
            CertificateCustomization = i.CertificateCustomization,
        }).ToList(),

        PromotionDiscount = o.PromotionDiscount,
        PromotionName = o.Promotion?.Name,
        PromotionDiscountType = o.Promotion != null ? o.Promotion.DiscountType.ToString() : null,
        PromotionDiscountValue = o.Promotion?.DiscountValue,

        PromoCodeDiscount = o.PromoCodeDiscount,
        PromoCodeDisplayName = o.PromoCode?.DisplayName,
        PromoCodeDiscountType = o.PromoCode != null ? o.PromoCode.DiscountType.ToString() : null,
        PromoCodeDiscountValue = o.PromoCode?.DiscountValue,
    };
}
