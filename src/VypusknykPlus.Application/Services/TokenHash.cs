using System.Security.Cryptography;
using System.Text;

namespace VypusknykPlus.Application.Services;

/// <summary>
/// The database keeps only hashes of session and letter tokens, so a copy of it opens no account.
/// The tokens are 64 random bytes, that is why a fast hash without salt is enough.
/// </summary>
public static class TokenHash
{
    public static string Of(string? token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token ?? ""))).ToLowerInvariant();
}
