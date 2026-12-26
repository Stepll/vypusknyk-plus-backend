using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.DTOs.Promotions;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.ValueObjects;

namespace VypusknykPlus.Application.Services;

public class OrderService : IOrderService
{
    private readonly AppDbContext _db;
    private readonly IOrderPricingService _pricing;
    private readonly ILogger<OrderService> _logger;
    private readonly IBackgroundTaskRunner _background;
    private readonly IPromotionService _promotions;
    private readonly IAppSettingsService _appSettings;

    public OrderService(AppDbContext db, IOrderPricingService pricing, ILogger<OrderService> logger, IBackgroundTaskRunner background, IPromotionService promotions, IAppSettingsService appSettings)
    {
        _db = db;
        _pricing = pricing;
        _logger = logger;
        _background = background;
        _promotions = promotions;
        _appSettings = appSettings;
    }

    public async Task<OrderResponse> CreateAsync(long? userId, CreateOrderRequest request)
    {
        var deliveryMethod = await _db.DeliveryMethods
            .FirstOrDefaultAsync(dm => dm.Slug == request.Delivery.Method.ToLower() && dm.IsEnabled)
            ?? throw new ArgumentException("Невідомий або неактивний метод доставки");

        var paymentMethod = await _db.PaymentMethods
            .FirstOrDefaultAsync(pm => pm.Slug == request.Payment.ToLower() && pm.IsEnabled)
            ?? throw new ArgumentException("Невідомий або неактивний метод оплати");

        var priced = await _pricing.PriceAsync(request.Items);
        for (var n = 0; n < priced.Count; n++)
        {
            var item = request.Items[n];
            if (priced[n].Error is { } error)
                throw new ArgumentException($"«{item.Name}»: {error}");
            // The customer must pay exactly what they saw; a stale cart is refreshed via /orders/quote
            if (Math.Abs(item.Price - priced[n].LineTotal / item.Qty) > 0.01m)
                throw new ArgumentException("Ціни в кошику застаріли. Оновіть сторінку та перевірте суму замовлення");
        }

        var productIds = request.Items
            .Where(i => i.ProductId.HasValue)
            .Select(i => (long)i.ProductId!.Value)
            .Distinct()
            .ToList();

        var productCategories = productIds.Count > 0
            ? await _db.Products
                .IgnoreQueryFilters()
                .Include(p => p.Category)
                .Where(p => productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Category.Name)
            : new Dictionary<long, string>();

        var orderItems = request.Items.Select((i, n) => new OrderItem
        {
            Name = i.Name,
            Quantity = i.Qty,
            Price = Math.Round(priced[n].LineTotal / i.Qty, 2),
            NamesData = i.NamesData,
            RibbonCustomization = i.RibbonCustomization,
            BadgeCustomization = i.BadgeCustomization,
            CertificateCustomization = i.CertificateCustomization,
            ProductCategory = i.ProductId.HasValue && productCategories.TryGetValue(i.ProductId.Value, out var cat) ? cat : null,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        }).ToList();

        var originalTotal = priced.Sum(p => p.LineTotal);
        var cartItems = request.Items.Select((i, n) => new CartItemForDiscount
        {
            ProductId = i.ProductId.HasValue ? (long)i.ProductId.Value : null,
            Qty = i.Qty,
            UnitPrice = priced[n].LineTotal / i.Qty
        }).ToList();

        // Lets a customer without an account see the order on the same device
        var guestToken = userId.HasValue ? null : request.GuestToken;

        request.Recipient.Phone = PhoneNumber.Normalize(request.Recipient.Phone) ?? "";
        if (!userId.HasValue && !string.IsNullOrWhiteSpace(request.Recipient.Phone))
            userId = await FindOrCreateGuestUserAsync(request.Recipient.Phone, request.Recipient.FullName);

        var discount = await _promotions.CalculateDiscountAsync(originalTotal, request.UserPromoCardId, userId, cartItems);
        var total = discount.FinalTotal;

        var allSettings = await _appSettings.GetPublicAsync();
        if (allSettings.TryGetValue("min_order_amount", out var minStr) && decimal.TryParse(minStr, out var minAmount) && total < minAmount)
            throw new ArgumentException($"Мінімальна сума замовлення — {minAmount:0} грн");

        var order = new Order
        {
            OrderNumber = GenerateOrderNumber(),
            StatusId = await _db.OrderStatuses
                .Where(s => s.Name == "Прийнято")
                .Select(s => s.Id)
                .FirstAsync(),
            Total = total,
            FreeDelivery = allSettings.TryGetValue("free_delivery_threshold", out var freeStr)
                && decimal.TryParse(freeStr, NumberStyles.Number, CultureInfo.InvariantCulture, out var freeFrom) && freeFrom > 0 && total >= freeFrom,
            PromotionId = discount.AppliedPromotion?.Id,
            PromotionDiscount = discount.PromotionDiscount,
            PromoCodeId = discount.AppliedPromoCode?.Id,
            PromoCodeDiscount = discount.PromoCodeDiscount,
            DeliveryMethodId = deliveryMethod.Id,
            DeliveryMethod = deliveryMethod,
            Delivery = new DeliveryInfo
            {
                City = request.Delivery.City,
                Warehouse = request.Delivery.Warehouse,
                CityRef = request.Delivery.CityRef?.ToString(),
                WarehouseRef = request.Delivery.WarehouseRef?.ToString(),
                PostalCode = request.Delivery.PostalCode
            },
            Recipient = new RecipientInfo
            {
                FullName = request.Recipient.FullName,
                Phone = request.Recipient.Phone
            },
            PaymentMethodId = paymentMethod.Id,
            PaymentMethod = paymentMethod,
            Email = request.Email,
            Comment = request.Comment,
            UserId = userId,
            IsAnonymous = false,
            GuestToken = guestToken,
            Items = orderItems,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _db.Orders.Add(order);
        await _db.SaveChangesAsync();

        await _promotions.RecordUsagesAsync(
            order.Id, userId,
            discount.AppliedPromotion?.Id, discount.PromotionDiscount,
            discount.AppliedPromoCode?.Id, discount.PromoCodeDiscount);

        _logger.LogInformation("Order {OrderNumber} created for user {UserId}, total {Total}",
            order.OrderNumber, userId, total);

        if (userId.HasValue)
        {
            var capturedUserId = userId.Value;
            _ = _background.Run("task check after order", sp => sp.GetRequiredService<ITaskService>()
                .CheckAndAwardAsync(capturedUserId, new TaskTrigger
                {
                    IsOrderPlaced = true,
                    OrderAmount = total,
                }));
        }

        var notifContext = new Dictionary<string, string>
        {
            ["orderNumber"] = order.OrderNumber,
            ["customerName"] = request.Recipient.FullName,
            ["customerPhone"] = request.Recipient.Phone ?? "",
            ["customerEmail"] = request.Email ?? "",
            ["total"] = originalTotal.ToString("F2"),
            ["itemCount"] = orderItems.Count.ToString(),
            ["deliveryCity"] = request.Delivery.City ?? "",
            ["deliveryMethod"] = deliveryMethod.Name,
            ["paymentMethod"] = paymentMethod.Name,
            ["comment"] = request.Comment ?? "",
        };
        var (orderId, orderNumber) = (order.Id, order.OrderNumber);
        _ = _background.Run("new order notification", sp => sp.GetRequiredService<INotificationService>()
            .OnNewOrderAsync(orderId, orderNumber, notifContext));

        var toEmail = request.Email;
        if (string.IsNullOrEmpty(toEmail) && userId.HasValue)
        {
            var user = await _db.Users.FindAsync(userId.Value);
            toEmail = user?.Email;
        }

        if (!string.IsNullOrEmpty(toEmail))
        {
            var mail = new OrderEmail(request.Recipient.FullName, orderNumber, total, paymentMethod.Slug, paymentMethod.Name, order.FreeDelivery,
                PaymentRequisites.From(allSettings));
            _ = _background.Run("order confirmation email", sp => sp.GetRequiredService<IEmailService>()
                .SendOrderConfirmationEmailAsync(toEmail, mail));
        }

        return MapToResponse(order);
    }

    private IQueryable<Order> FullOrders() => _db.Orders
        .Include(o => o.Items)
        .Include(o => o.OrderStatus)
        .Include(o => o.DeliveryMethod)
        .Include(o => o.PaymentMethod)
        .Include(o => o.Payments)
        .Include(o => o.Waybill);

    public async Task<OrderListResponse> GetUserOrdersAsync(long userId)
    {
        var orders = await FullOrders()
            .Where(o => o.UserId == userId)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();

        return new OrderListResponse
        {
            Items = orders.Select(MapToResponse).ToList()
        };
    }

    public async Task<OrderResponse?> GetByIdAsync(long userId, long orderId)
    {
        var order = await FullOrders()
            .FirstOrDefaultAsync(o => o.Id == orderId && o.UserId == userId);

        return order is null ? null : MapToResponse(order);
    }

    public async Task<OrderListResponse> GetGuestOrdersAsync(string guestToken)
    {
        var orders = await FullOrders()
            .Where(o => o.GuestToken == guestToken)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();

        return new OrderListResponse { Items = orders.Select(MapToResponse).ToList() };
    }

    public async Task ClaimGuestOrdersAsync(long userId, string userEmail, string? guestToken)
    {
        var orders = await _db.Orders
            .Where(o => o.UserId == null && (o.GuestToken == guestToken || o.Email == userEmail)
                || guestToken != null && o.GuestToken == guestToken && o.User!.IsGuest)
            .ToListAsync();

        foreach (var order in orders)
        {
            order.UserId = userId;
            order.IsAnonymous = true;
        }

        if (orders.Count > 0)
        {
            await _db.SaveChangesAsync();
            _logger.LogInformation("Claimed {Count} guest orders for user {UserId}", orders.Count, userId);
        }
    }

    private async Task<long> FindOrCreateGuestUserAsync(string phone, string fullName)
    {
        var existing = await _db.Users
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Phone == phone && !u.IsDeleted);

        if (existing is not null)
            return existing.Id;

        var guest = new User
        {
            IsGuest = true,
            FullName = fullName,
            Phone = phone,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _db.Users.Add(guest);
        await _db.SaveChangesAsync();
        return guest.Id;
    }

    private static string GenerateOrderNumber()
    {
        return "VIP-" + Guid.NewGuid().ToString("N")[..6].ToUpper();
    }

    private static OrderResponse MapToResponse(Order o) => new()
    {
        Id = o.Id,
        OrderNumber = o.OrderNumber,
        Date = o.CreatedAt,
        Status = o.OrderStatus?.Name ?? string.Empty,
        Items = o.Items.Select(i => new OrderItemResponse
        {
            Name = i.Name,
            Qty = i.Quantity,
            Price = i.Price
        }).ToList(),
        Total = o.Total,
        FreeDelivery = o.FreeDelivery,
        Delivery = new OrderDeliveryResponse
        {
            Method = o.DeliveryMethod?.Slug ?? string.Empty,
            City = o.Delivery.City,
            Warehouse = o.Delivery.Warehouse,
            PostalCode = o.Delivery.PostalCode,
            TrackingNumber = o.Waybill?.Number,
            TrackingStatus = o.Waybill?.Status
        },
        Recipient = new OrderRecipientResponse
        {
            FullName = o.Recipient.FullName,
            Phone = o.Recipient.Phone
        },
        Payment = o.PaymentMethod?.Slug ?? string.Empty,
        PaymentName = o.PaymentMethod?.Name ?? string.Empty,
        RequiredPrepayment = OrderPayment.Required(o.PaymentMethod?.Slug, o.Total),
        PaidAmount = o.Payments.Sum(p => p.Amount),
        Comment = o.Comment
    };
}
