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

public partial class OrderService : IOrderService
{
    private const string AcceptedStatus = "Прийнято";

    private readonly AppDbContext _db;
    private readonly IOrderPricingService _pricing;
    private readonly ILogger<OrderService> _logger;
    private readonly IBackgroundTaskRunner _background;
    private readonly IPromotionService _promotions;
    private readonly IAppSettingsService _appSettings;
    private readonly IImageService _images;

    public OrderService(AppDbContext db, IOrderPricingService pricing, ILogger<OrderService> logger, IBackgroundTaskRunner background, IPromotionService promotions, IAppSettingsService appSettings, IImageService images)
    {
        _db = db;
        _pricing = pricing;
        _logger = logger;
        _background = background;
        _promotions = promotions;
        _appSettings = appSettings;
        _images = images;
    }

    public async Task<OrderResponse> CreateAsync(long? userId, CreateOrderRequest request, string source = OrderSource.Site)
    {
        // What an assistant collected belongs to nobody until a person confirms it:
        // no guest record, no use of a discount, no letters
        var draft = source == OrderSource.Agent;
        if (draft)
        {
            userId = null;
            request.UserPromoCardId = null;
        }

        var (deliveryMethod, paymentMethod) = await MethodsAsync(request);
        var (orderItems, cartItems, originalTotal) = await PriceItemsAsync(request, checkPrices: true);

        // Lets a customer without an account see the order on the same device.
        // For a draft it is the secret part of the link to its page, so only the server makes it.
        var guestToken = draft ? Guid.NewGuid().ToString() : userId.HasValue ? null : request.GuestToken;

        // Discounts and promo cards belong to the signed-in buyer, a typed phone does not open them
        var accountId = userId;
        request.Recipient.Phone = PhoneNumber.Normalize(request.Recipient.Phone) ?? "";
        if (!draft && !userId.HasValue && !string.IsNullOrWhiteSpace(request.Recipient.Phone))
            userId = await FindOrCreateGuestUserAsync(request.Recipient.Phone, request.Recipient.FullName);

        // From here to the commit parallel orders of the same buyer or with the same promo code wait for each other,
        // so a one-time discount or the last use of a code goes to one order only
        await using var transaction = await RowLock.BeginAsync(_db);
        if (accountId.HasValue) await RowLock.UserAsync(_db, accountId.Value);
        if (request.UserPromoCardId.HasValue) await RowLock.PromoCodeAsync(_db, request.UserPromoCardId.Value);

        var discount = await _promotions.CalculateDiscountAsync(originalTotal, request.UserPromoCardId, accountId, cartItems);
        if (request.ExpectedTotal is { } expected && Math.Abs(expected - discount.FinalTotal) > 0.05m)
            throw new ArgumentException("Знижка змінилась, тому сума замовлення інша. Перевірте її та підтвердьте ще раз");

        var order = new Order
        {
            OrderNumber = OrderCode.New(),
            OrderStatus = await _db.OrderStatuses.FirstAsync(s => draft ? s.IsDraft : s.Name == AcceptedStatus),
            Source = source,
            Channel = source == OrderSource.Site ? VisitChannel.Known(request.Channel) : null,
            AdClick = source == OrderSource.Site ? VisitChannel.AdClick(request.AdClick) : null,
            UserId = userId,
            IsAnonymous = false,
            GuestToken = guestToken,
            Items = orderItems,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        Fill(order, request, deliveryMethod, paymentMethod);
        await SetTotalsAsync(order, discount);

        _db.Orders.Add(order);
        await _db.SaveChangesAsync();

        if (!draft) await RecordDiscountsAsync(order);
        if (transaction is not null) await transaction.CommitAsync();

        _logger.LogInformation("Order {OrderNumber} created for user {UserId}, total {Total}",
            order.OrderNumber, userId, order.Total);

        if (!draft) Announce(order);
        var response = await ToResponseAsync(order);
        if (draft) response.DraftToken = guestToken;
        return response;
    }

    private async Task<(DeliveryMethod, PaymentMethod)> MethodsAsync(CreateOrderRequest request)
    {
        var deliveryMethod = await _db.DeliveryMethods
            .FirstOrDefaultAsync(dm => dm.Slug == request.Delivery.Method.ToLower() && dm.IsEnabled)
            ?? throw new ArgumentException("Невідомий або неактивний метод доставки");

        var paymentMethod = await _db.PaymentMethods
            .FirstOrDefaultAsync(pm => pm.Slug == request.Payment.ToLower() && pm.IsEnabled)
            ?? throw new ArgumentException("Невідомий або неактивний метод оплати");

        // Nobody else will buy a ribbon with someone's name
        if (paymentMethod.Slug == PaymentMethod.CashOnDelivery && request.Items.Any(OrderPricingService.HasNames))
            throw new ArgumentException("Вироби з іменами виготовляємо після передоплати. Оберіть інший спосіб оплати");

        return (deliveryMethod, paymentMethod);
    }

    /// <param name="checkPrices">Refuse the request when the buyer saw other prices.</param>
    private async Task<(List<OrderItem> Items, List<CartItemForDiscount> Cart, decimal Total)> PriceItemsAsync(CreateOrderRequest request, bool checkPrices)
    {
        foreach (var item in request.Items)
            BuyerData.CheckPhoto(item.BadgeCustomization?.PhotoUrl, _images.StorageUrl);

        var priced = await _pricing.PriceAsync(request.Items);
        for (var n = 0; n < priced.Count; n++)
        {
            var item = request.Items[n];
            if (priced[n].Error is { } error)
                throw new ArgumentException($"«{item.Name}»: {error}");
            // The customer must pay exactly what they saw; a stale cart is refreshed via /orders/quote
            if (checkPrices && Math.Abs(item.Price - priced[n].LineTotal / item.Qty) > 0.01m)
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
            ProductId = i.ProductId,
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

        return (orderItems, cartItems, originalTotal);
    }

    private static void Fill(Order order, CreateOrderRequest request, DeliveryMethod deliveryMethod, PaymentMethod paymentMethod)
    {
        order.DeliveryMethodId = deliveryMethod.Id;
        order.DeliveryMethod = deliveryMethod;
        order.Delivery = deliveryMethod.Slug == Pickup.Slug ? new DeliveryInfo { City = Pickup.City } : new DeliveryInfo
        {
            City = request.Delivery.City,
            Warehouse = request.Delivery.Warehouse,
            CityRef = request.Delivery.CityRef?.ToString(),
            WarehouseRef = request.Delivery.WarehouseRef?.ToString(),
            PostalCode = request.Delivery.PostalCode
        };
        order.Recipient = new RecipientInfo
        {
            FullName = request.Recipient.FullName,
            Phone = PhoneNumber.Normalize(request.Recipient.Phone) ?? ""
        };
        order.PaymentMethodId = paymentMethod.Id;
        order.PaymentMethod = paymentMethod;
        order.Email = request.Email;
        order.Comment = request.Comment;
    }

    private async Task SetTotalsAsync(Order order, CalculateDiscountResponse discount)
    {
        var total = discount.FinalTotal;
        var allSettings = await _appSettings.GetPublicAsync();
        if (allSettings.TryGetValue("min_order_amount", out var minStr) && decimal.TryParse(minStr, out var minAmount) && total < minAmount)
            throw new ArgumentException($"Мінімальна сума замовлення — {minAmount:0} грн");

        order.Total = total;
        order.FreeDelivery = !Pickup.Is(order) && allSettings.TryGetValue("free_delivery_threshold", out var freeStr)
            && decimal.TryParse(freeStr, NumberStyles.Number, CultureInfo.InvariantCulture, out var freeFrom) && freeFrom > 0 && total >= freeFrom;
        order.PromotionId = discount.AppliedPromotion?.Id;
        order.PromotionDiscount = discount.PromotionDiscount;
        order.PromoCodeId = discount.AppliedPromoCode?.Id;
        order.PromoCodeDiscount = discount.PromoCodeDiscount;
    }

    /// <summary>
    /// A person confirmed the draft: it becomes an ordinary order, and everything that happens
    /// right after an order is placed happens now.
    /// </summary>
    public async Task ConfirmDraftAsync(long orderId)
    {
        await using var transaction = await RowLock.BeginAsync(_db);
        await RowLock.OrderAsync(_db, orderId); // two confirmations at once must not announce it twice
        var order = await FullOrders().FirstOrDefaultAsync(o => o.Id == orderId)
            ?? throw new KeyNotFoundException("Замовлення не знайдено");
        await AcceptDraftAsync(order, null);
        if (transaction is not null) await transaction.CommitAsync();

        _logger.LogInformation("Draft order {OrderNumber} confirmed in the admin panel", order.OrderNumber);
        Announce(order);
    }

    private async Task AcceptDraftAsync(Order order, long? accountId)
    {
        if (!order.OrderStatus.IsDraft) throw new ArgumentException("Замовлення вже підтверджено");

        order.UserId ??= accountId;
        if (!order.UserId.HasValue && !string.IsNullOrWhiteSpace(order.Recipient.Phone))
            order.UserId = await FindOrCreateGuestUserAsync(order.Recipient.Phone, order.Recipient.FullName);
        order.OrderStatus = await _db.OrderStatuses.FirstAsync(s => s.Name == AcceptedStatus);
        order.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await RecordDiscountsAsync(order);
    }

    private Task RecordDiscountsAsync(Order order) => _promotions.RecordUsagesAsync(
        order.Id, order.UserId, order.PromotionId, order.PromotionDiscount, order.PromoCodeId, order.PromoCodeDiscount);

    /// <summary>Tasks of the buyer, the notification for admins and the letter with the payment details.</summary>
    private void Announce(Order order)
    {
        var total = order.Total;
        if (order.UserId.HasValue)
        {
            var capturedUserId = order.UserId.Value;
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
            ["customerName"] = order.Recipient.FullName,
            ["customerPhone"] = order.Recipient.Phone ?? "",
            ["customerEmail"] = order.Email ?? "",
            ["total"] = (total + order.PromotionDiscount + order.PromoCodeDiscount).ToString("F2"),
            ["itemCount"] = order.Items.Count.ToString(),
            ["deliveryCity"] = order.Delivery.City ?? "",
            ["deliveryMethod"] = order.DeliveryMethod.Name,
            ["paymentMethod"] = order.PaymentMethod.Name,
            ["comment"] = order.Comment ?? "",
        };
        var (orderId, orderNumber) = (order.Id, order.OrderNumber);
        _ = _background.Run("new order notification", sp => sp.GetRequiredService<INotificationService>()
            .OnNewOrderAsync(orderId, orderNumber, notifContext));

        _ = _background.Run("order confirmation email", sp => sp.GetRequiredService<ICustomerNotifier>().OrderPlacedAsync(orderId));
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
            Items = await ToResponsesAsync(orders)
        };
    }

    public async Task<OrderResponse?> GetByIdAsync(long userId, long orderId)
    {
        var order = await FullOrders()
            .FirstOrDefaultAsync(o => o.Id == orderId && o.UserId == userId);

        if (order is null) return null;
        var response = await ToResponseAsync(order);
        response.Contents = ContentsOf(order);
        return response;
    }

    public async Task<OrderListResponse> GetGuestOrdersAsync(string guestToken, long? telegramId = null)
    {
        if (string.IsNullOrWhiteSpace(guestToken)) return new OrderListResponse();

        var orders = await FullOrders().Confirmed(_db)
            .Where(o => o.GuestToken == guestToken || telegramId != null && o.TelegramId == telegramId)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();

        return new OrderListResponse { Items = await ToResponsesAsync(orders) };
    }

    /// <summary>
    /// Moves orders made without an account to the buyer's account. Proof that they are the buyer's own:
    /// the token kept on the same device, the Telegram they connected to the order, or the same e-mail if the account has confirmed it.
    /// </summary>
    public async Task ClaimGuestOrdersAsync(long userId, string? guestToken, long? telegramId = null)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId && !u.IsGuest);
        if (user is null) return;

        var token = string.IsNullOrWhiteSpace(guestToken) ? null : guestToken;
        var email = user.IsEmailVerified && !string.IsNullOrWhiteSpace(user.Email) ? user.Email.ToLowerInvariant() : null;
        if (token is null && email is null && telegramId is null) return;

        var orders = await _db.Orders.Confirmed(_db)
            .Where(o => o.UserId == null || o.User!.IsGuest)
            .Where(o => token != null && o.GuestToken == token || telegramId != null && o.TelegramId == telegramId
                || email != null && o.Email != null && o.Email.ToLower() == email)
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

    /// <summary>
    /// Null when the phone belongs to an account: whoever typed it is not signed in,
    /// so the order must not touch that account's orders, promo codes and tasks.
    /// </summary>
    private async Task<long?> FindOrCreateGuestUserAsync(string phone, string fullName)
    {
        var existing = await _db.Users
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Phone == phone);

        if (existing is not null)
            return existing is { IsGuest: true, IsDeleted: false } ? existing.Id : null;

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

    private async Task<OrderResponse> ToResponseAsync(Order order) => (await ToResponsesAsync([order]))[0];

    private async Task<List<OrderResponse>> ToResponsesAsync(List<Order> orders)
    {
        // Settings are read now: the address may be filled in or changed after the order. A draft can be made by anyone, so it has no address
        var place = orders.Any(o => Pickup.Is(o) && !o.OrderStatus.IsDraft) ? Pickup.Place(await _appSettings.GetPublicAsync()) : null;
        return orders.Select(o =>
        {
            var response = MapToResponse(o);
            if (Pickup.Is(o)) response.Delivery.Warehouse = o.OrderStatus.IsDraft ? "адресу й час покажемо після підтвердження" : place;
            return response;
        }).ToList();
    }

    private static OrderResponse MapToResponse(Order o) => new()
    {
        Id = o.Id,
        OrderNumber = o.OrderNumber,
        Date = o.CreatedAt,
        Status = o.OrderStatus?.Name ?? string.Empty,
        Items = InOrder(o).Select(i => new OrderItemResponse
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
            TrackingNumber = o.Waybill?.Number ?? o.TrackingNumber,
            TrackingStatus = o.Waybill?.Status
        },
        Recipient = new OrderRecipientResponse
        {
            FullName = o.Recipient.FullName,
            Phone = o.Recipient.Phone
        },
        Payment = o.PaymentMethod?.Slug ?? string.Empty,
        PaymentName = Pickup.PaymentName(o) ?? string.Empty,
        RequiredPrepayment = OrderPayment.Required(o.PaymentMethod?.Slug, o.Total),
        PaidAmount = o.Payments.Sum(p => p.Amount),
        Comment = o.Comment
    };
}
