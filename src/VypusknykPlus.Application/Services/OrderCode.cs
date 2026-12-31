using System.Security.Cryptography;

namespace VypusknykPlus.Application.Services;

/// <summary>The number of an order, 4827-1593: only digits, so it is easy to dictate, and random, so it can't be guessed.</summary>
public static class OrderCode
{
    public static string New()
    {
        var n = RandomNumberGenerator.GetInt32(10_000_000, 100_000_000);
        return $"{n / 10_000}-{n % 10_000:0000}";
    }

    /// <summary>What a person typed as it is stored: "№ 48271593" is 4827-1593. Other text is only trimmed.</summary>
    public static string Normalize(string? typed)
    {
        var text = (typed ?? "").Trim().TrimStart('№', '#').Trim().ToUpperInvariant();
        var digits = text.Replace(" ", "").Replace("-", "").Replace("–", "");
        return digits.Length == 8 && digits.All(char.IsAsciiDigit) ? $"{digits[..4]}-{digits[4..]}" : text;
    }
}
