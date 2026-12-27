using System.Buffers.Binary;
using System.Security.Cryptography;

namespace VypusknykPlus.Application.Services;

/// <summary>Codes of Google Authenticator and similar apps (RFC 6238: SHA-1, 30 seconds, 6 digits).</summary>
public static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static long StepAt(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeSeconds() / 30;

    public static string Code(byte[] secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var hash = HMACSHA1.HashData(secret, counter);
        var value = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0xF, 4)) & 0x7FFFFFFF;
        return (value % 1_000_000).ToString("D6");
    }

    /// <summary>
    /// The step of a valid code or null. The neighbouring steps are accepted too, because phone clocks differ;
    /// steps up to <paramref name="lastStep"/> are not, because a code works once.
    /// </summary>
    public static long? Match(byte[] secret, string code, long lastStep, DateTime utc)
    {
        for (var step = StepAt(utc) - 1; step <= StepAt(utc) + 1; step++)
            if (step > lastStep && Code(secret, step) == code) return step;
        return null;
    }

    public static string Base32(byte[] data)
    {
        var text = new System.Text.StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                text.Append(Alphabet[(buffer >> bits) & 31]);
            }
            buffer &= (1 << bits) - 1;
        }
        if (bits > 0) text.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return text.ToString();
    }
}
