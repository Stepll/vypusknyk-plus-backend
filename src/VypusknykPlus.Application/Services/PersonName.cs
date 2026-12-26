using System.Text.RegularExpressions;

namespace VypusknykPlus.Application.Services;

/// <summary>Names go into e-mails sent by the shop, so they must not carry links or markup.</summary>
public static partial class PersonName
{
    public const int MaxLength = 200;
    public const string FormatMessage = "Ім'я не може містити посилання чи спеціальні символи";

    public static bool IsSafe(string? name) => string.IsNullOrEmpty(name) || !Unsafe().IsMatch(name);

    // Markup, line breaks, "https://...", "www.x" and "site.com"; initials like "Коваль О.І." are fine
    [GeneratedRegex(@"[<>/\\@\r\n]|www\.|[a-z0-9-]{2,}\.[a-z]{2,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Unsafe();
}
