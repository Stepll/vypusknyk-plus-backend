using System.Net;

namespace VypusknykPlus.Application.Services;

/// <summary>The account customers pay to, from the shop settings.</summary>
public record PaymentRequisites(string Recipient, string Iban, string TaxId, string Bank)
{
    /// <summary>UA00 can't be a real account: its check digits are never 00.</summary>
    public bool IsTest => Iban.Replace(" ", "").StartsWith("UA00", StringComparison.OrdinalIgnoreCase);

    public static PaymentRequisites? From(IReadOnlyDictionary<string, string> settings)
    {
        string Get(string key) => settings.TryGetValue(key, out var v) ? v.Trim() : "";
        var iban = Get("payment_iban");
        return iban == "" ? null : new(Get("payment_recipient"), iban, Get("payment_tax_id"), Get("payment_bank"));
    }

    /// <summary>The same words as in PaymentRequisites.tsx of the shop. The number tells whose payment it is.</summary>
    public static string Purpose(string orderNumber) => $"Оплата за товар, замовлення {orderNumber}";

    public string ToHtml(string orderNumber)
    {
        static string Row(string label, string value) =>
            value == "" ? "" : $"<br/>{label}: <strong>{WebUtility.HtmlEncode(value)}</strong>";

        var warning = IsTest
            ? "<p style=\"color: #dc2626;\"><strong>Реквізити тестові, не сплачуйте за ними.</strong> Справжні надішле менеджер.</p>"
            : "";
        return $"""
            {warning}<p>Реквізити для оплати:{Row("Отримувач", Recipient)}{Row("IBAN", Iban)}{Row("ЄДРПОУ / ІПН", TaxId)}{Row("Банк", Bank)}{Row("Призначення", Purpose(orderNumber))}</p>
            """;
    }
}
