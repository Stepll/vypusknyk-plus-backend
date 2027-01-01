using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

/// <summary>
/// The buyer comes for the order to Vinnytsia: no parcel, nothing to pay for delivery. The status «Відправлено» means here
/// that the order is ready. The same words are in utils/delivery.ts of the shop and ui.py of the bot.
/// </summary>
public static class Pickup
{
    public const string Slug = "pickup";
    public const string City = "Вінниця";
    /// <summary>Address and hours. Only a buyer with a placed order sees them, never the public settings.</summary>
    public const string PlaceSetting = "pickup_place";

    public static bool Is(Order order) => order.DeliveryMethod?.Slug == Slug;

    public static string Place(IReadOnlyDictionary<string, string>? settings) =>
        settings?.GetValueOrDefault(PlaceSetting)?.Trim() is { Length: > 0 } place ? place : "адресу й час повідомить менеджер";

    public static string StatusName(Order order) =>
        Is(order) && order.OrderStatus.Name == CustomerNotifier.ShippedStatus ? "Готове, можна забирати" : order.OrderStatus.Name;

    /// <summary>There is no carrier to collect the money, so «Накладний платіж» would be a riddle.</summary>
    public static string? PaymentName(Order order) =>
        Is(order) && order.PaymentMethod?.Slug == PaymentMethod.CashOnDelivery ? "Оплата при отриманні" : order.PaymentMethod?.Name;
}
