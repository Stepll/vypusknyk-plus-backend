using System.Text.Json;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.ValueObjects;

namespace VypusknykPlus.Application.Services;

/// <summary>
/// Limits for what a buyer sends. They are far above any real order:
/// their job is to stop somebody from filling the database or hanging the server.
/// </summary>
public static class BuyerData
{
    public const int MaxItems = 200;
    public const int MaxDesigns = 100;
    /// <summary>The shop shrinks photos before sending, this is about 6 MB of picture.</summary>
    public const int MaxPhoto = 8 * 1024 * 1024;
    /// <summary>For endpoints that take photos; the rest live with the common 2 MB.</summary>
    public const int PhotoBody = 15 * 1024 * 1024;
    public const int MaxCertificate = 50_000;
    public const int CommonBody = 2 * 1024 * 1024;
    private const int MaxNames = 5000, MaxName = 200, MaxText = 500, MaxLong = 3000;

    private static readonly string[] PhotoTypes = ["data:image/jpeg;base64,", "data:image/png;base64,", "data:image/webp;base64,"];

    /// <summary>
    /// A photo is either inside the data itself or in our own storage. Any other address would make
    /// the admin panel open somebody else's site.
    /// </summary>
    public static bool IsSafePhoto(string? url, string storageUrl)
    {
        if (string.IsNullOrEmpty(url)) return true;
        if (url.Length > MaxPhoto) return false;
        if (url.StartsWith(storageUrl, StringComparison.Ordinal) && !url.Contains("..")) return true;
        var type = PhotoTypes.FirstOrDefault(t => url.StartsWith(t, StringComparison.Ordinal));
        return type is not null && url.AsSpan(type.Length).IndexOfAnyExcept(Base64) < 0;
    }

    private static readonly System.Buffers.SearchValues<char> Base64 =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/=");

    public static void CheckPhoto(string? url, string storageUrl)
    {
        if (!IsSafePhoto(url, storageUrl))
            throw new ArgumentException(url!.Length > MaxPhoto
                ? "Фото для значка завелике. Оберіть менше"
                : "Фото для значка не підходить. Додайте його ще раз у форматі JPG, PNG або WebP");
    }

    /// <summary>Null when the size of the texts and lists is fine.</summary>
    public static string? TooLong(CreateOrderItemRequest item)
    {
        if (item.NamesData is { } n)
        {
            if (Over(MaxText, n.School) || n.Groups.Count > 100 || n.Groups.Any(g => Over(MaxText, g.ClassName)))
                return "завеликий список класів";
            if (n.Groups.Any(g => (g.Names?.Length ?? 0) > MaxNames * 60) || n.Groups.Sum(g => Lines(g.Names)) > MaxNames)
                return "завеликий список імен";
        }
        if (item.RibbonCustomization is { } r && (Over(MaxLong, r.Comment) || Over(MaxText, r.MainText, r.School, r.PrintType,
                r.Color, r.Material, r.TextColor, r.ExtraTextColor, r.Font, r.DesignName)))
            return "задовгий текст на стрічці";
        if (item.BadgeCustomization is { } b)
        {
            if (Over(MaxLong, b.Comment) || Over(MaxText, b.SizeLabel, b.TopText, b.BottomText, b.TextColorHex, b.FontSlug, b.DesignName, b.NamesTextPosition))
                return "задовгий текст на значку";
            if (TooMany(b.Names)) return "завеликий список імен";
        }
        if (item.CertificateCustomization is { } c)
        {
            if (Over(MaxLong, c.Comment, c.BodyText) || Over(MaxText, c.TemplateName, c.PaperTypeName, c.Orientation, c.Title, c.Organization,
                    c.Year, c.SignerName, c.SignerTitle, c.Signer2Name, c.Signer2Title, c.AdditionalText, c.FontFamily, c.DesignName))
                return "задовгий текст у грамоті";
            if (TooMany(c.Names)) return "завеликий список імен";
        }
        return null;
    }

    public static string? TooLong(RibbonState? s) =>
        s is null ? null
        : Over(MaxLong, s.Comment) || Over(MaxText, s.School, s.TextColor, s.ExtraTextColor) || s.Classes.Count > 100
          || s.Classes.Any(c => Over(MaxText, c.ClassName) || (c.Names?.Length ?? 0) > MaxNames * 60)
          || s.Classes.Sum(c => Lines(c.Names)) > MaxNames
            ? "Дизайн завеликий" : null;

    /// <summary>Badge and certificate designs are stored as the shop sent them, so check size and photo.</summary>
    public static string DesignJson(string name, JsonElement state, int maxLength, string storageUrl)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200) throw new ArgumentException("Назва дизайну має містити від 1 до 200 символів");
        if (state.ValueKind != JsonValueKind.Object) throw new ArgumentException("Некоректний дизайн");
        var json = state.GetRawText();
        if (json.Length > maxLength) throw new ArgumentException("Дизайн завеликий");
        // Every property with this name: a repeated one would hide behind the last
        foreach (var p in state.EnumerateObject().Where(p => p.Name.Equals("photoUrl", StringComparison.OrdinalIgnoreCase)))
        {
            if (p.Value.ValueKind == JsonValueKind.Null) continue;
            if (p.Value.ValueKind != JsonValueKind.String) throw new ArgumentException("Некоректний дизайн");
            CheckPhoto(p.Value.GetString(), storageUrl);
        }
        return json;
    }

    public static void CheckCount(int saved)
    {
        if (saved >= MaxDesigns) throw new ArgumentException($"Можна зберегти до {MaxDesigns} дизайнів. Видаліть непотрібні");
    }

    private static bool Over(int max, params string?[] texts) => texts.Any(t => t?.Length > max);
    private static bool TooMany(List<string>? names) => names is not null && (names.Count > MaxNames || names.Any(n => n?.Length > MaxName));
    private static int Lines(string? text) => string.IsNullOrEmpty(text) ? 0 : text.Count(c => c == '\n') + 1;
}
