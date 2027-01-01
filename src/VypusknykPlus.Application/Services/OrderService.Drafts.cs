using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

/// <summary>
/// The page where the buyer checks what an AI assistant has collected, corrects and confirms it.
/// Whoever has the link is the buyer: its token is made by the server and is known only to them and the assistant.
/// </summary>
public partial class OrderService
{
    private const string DraftNotFound = "Замовлення за цим посиланням не знайдено";
    private const string DraftConfirmed = "Замовлення вже підтверджено. Щоб щось змінити, напишіть нам";
    private const string DraftChanged = "Замовлення змінилось, поки сторінка була відкрита. Перевірте його ще раз";

    public async Task<OrderDraftResponse> GetDraftAsync(string token) => await MapDraftAsync(await FindDraftAsync(token));

    public async Task<OrderDraftResponse> UpdateDraftAsync(string token, UpdateOrderDraftRequest request)
    {
        await using var transaction = await RowLock.BeginAsync(_db);
        var order = await LockDraftAsync(token, request.Version);

        var content = request.Content;
        var (deliveryMethod, paymentMethod) = await MethodsAsync(content);
        Fill(order, content, deliveryMethod, paymentMethod);
        var items = await RepriceAsync(order, content);
        _db.OrderItems.RemoveRange(order.Items);
        order.Items = items;
        await _db.SaveChangesAsync();
        if (transaction is not null) await transaction.CommitAsync();

        _logger.LogInformation("Draft order {OrderNumber} corrected by the buyer", order.OrderNumber);
        return await MapDraftAsync(order);
    }

    public async Task<OrderDraftResponse> ConfirmDraftAsync(string token, ConfirmOrderDraftRequest request, long? accountId)
    {
        await using var transaction = await RowLock.BeginAsync(_db);
        var order = await LockDraftAsync(token, request.Version);

        // The draft may be days old: prices and discounts must be the ones of today, and seen by the buyer
        var seen = order.Total;
        var content = ToRequest(order);
        await MethodsAsync(content);
        var items = await RepriceAsync(order, content);
        foreach (var (item, current) in InOrder(order).Zip(items)) item.Price = current.Price;
        if (Math.Abs(order.Total - seen) > 0.05m)
        {
            await _db.SaveChangesAsync();
            if (transaction is not null) await transaction.CommitAsync();
            throw new ArgumentException("Ціна або знижка змінилась. Перевірте нову суму й підтвердьте ще раз");
        }

        await AcceptDraftAsync(order, accountId);
        if (transaction is not null) await transaction.CommitAsync();

        _logger.LogInformation("Draft order {OrderNumber} confirmed by the buyer", order.OrderNumber);
        Announce(order);
        return await MapDraftAsync(order);
    }

    private async Task<Order> FindDraftAsync(string token) =>
        (string.IsNullOrWhiteSpace(token) ? null : await FullOrders()
            .FirstOrDefaultAsync(o => o.GuestToken == token && o.Source == OrderSource.Agent))
        ?? throw new KeyNotFoundException(DraftNotFound);

    private async Task<Order> LockDraftAsync(string token, long version)
    {
        var id = await _db.Orders.Where(o => o.GuestToken == token && o.Source == OrderSource.Agent)
            .Select(o => (long?)o.Id).FirstOrDefaultAsync() ?? throw new KeyNotFoundException(DraftNotFound);
        await RowLock.OrderAsync(_db, id);
        var order = await FindDraftAsync(token);
        if (!order.OrderStatus.IsDraft) throw new ArgumentException(DraftConfirmed);
        if (VersionOf(order) != version) throw new ArgumentException(DraftChanged);
        return order;
    }

    private static IEnumerable<OrderItem> InOrder(Order order) => order.Items.OrderBy(i => i.Id);

    /// <summary>Sets the current totals of the order and returns its items with current prices.</summary>
    private async Task<List<OrderItem>> RepriceAsync(Order order, CreateOrderRequest content)
    {
        var (items, cart, total) = await PriceItemsAsync(content, checkPrices: false);
        var discount = await _promotions.CalculateDiscountAsync(total, null, null, cart);
        await SetTotalsAsync(order, discount);
        order.UpdatedAt = DateTime.UtcNow;
        return items;
    }

    private static long VersionOf(Order order) => new DateTimeOffset(order.UpdatedAt, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private async Task<OrderDraftResponse> MapDraftAsync(Order order) => new()
    {
        Version = VersionOf(order),
        IsDraft = order.OrderStatus.IsDraft,
        Content = ToRequest(order),
        Order = await ToResponseAsync(order),
        Discount = order.PromotionDiscount + order.PromoCodeDiscount
    };

    private static List<CreateOrderItemRequest> ContentsOf(Order order) => InOrder(order).Select(i => new CreateOrderItemRequest
    {
        ProductId = (int?)i.ProductId,
        Name = i.Name,
        Qty = i.Quantity,
        Price = i.Price,
        NamesData = i.NamesData,
        RibbonCustomization = i.RibbonCustomization,
        BadgeCustomization = i.BadgeCustomization,
        CertificateCustomization = i.CertificateCustomization
    }).ToList();

    private static CreateOrderRequest ToRequest(Order order) => new()
    {
        Items = ContentsOf(order),
        Delivery = new CreateOrderDeliveryRequest
        {
            Method = order.DeliveryMethod?.Slug ?? string.Empty,
            City = order.Delivery.City,
            Warehouse = order.Delivery.Warehouse,
            CityRef = Guid.TryParse(order.Delivery.CityRef, out var city) ? city : null,
            WarehouseRef = Guid.TryParse(order.Delivery.WarehouseRef, out var warehouse) ? warehouse : null,
            PostalCode = order.Delivery.PostalCode
        },
        Recipient = new CreateOrderRecipientRequest { FullName = order.Recipient.FullName, Phone = order.Recipient.Phone ?? string.Empty },
        Payment = order.PaymentMethod?.Slug ?? string.Empty,
        Email = order.Email,
        Comment = order.Comment
    };
}
