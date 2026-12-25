using System.Text.RegularExpressions;

namespace VypusknykPlus.Application.Services;

/// <summary>Phones are stored and compared as +380XXXXXXXXX, whatever way they were typed.</summary>
public static partial class PhoneNumber
{
    public const string FormatMessage = "Телефон має бути у форматі +380XXXXXXXXX";

    /// <summary>Null when the phone is empty; throws when it is not a Ukrainian number.</summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return TryNormalize(raw, out var phone) ? phone : throw new ArgumentException(FormatMessage);
    }

    public static bool IsValid(string? raw) => TryNormalize(raw, out _);

    private static bool TryNormalize(string? raw, out string phone)
    {
        var match = Format().Match(Separators().Replace(raw ?? "", ""));
        phone = "+380" + match.Groups[1].Value;
        return match.Success;
    }

    [GeneratedRegex(@"[\s()\-]")]
    private static partial Regex Separators();

    [GeneratedRegex(@"^(?:\+?380|80|0)([0-9]{9})$")]
    private static partial Regex Format();
}
