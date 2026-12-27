using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace VypusknykPlus.Application.Services;

/// <summary>
/// Keys for admin sign-in, all derived from Jwt:Key: a copy of the database alone gives neither the second factor
/// nor the recovery codes. A new Jwt:Key therefore switches the second factor off for everybody, see CLAUDE.md.
/// </summary>
public class AdminSecrets(IOptions<JwtSettings> jwt, IConfiguration config)
{
    private readonly byte[] _key = Encoding.UTF8.GetBytes(jwt.Value.Key);

    public string? SuperAdminEmail { get; } = config["Admin:Email"];
    private readonly string? _superAdminPassword = config["Admin:Password"];

    /// <summary>
    /// Goes into the token and is compared on every request: a changed password or role ends the sessions of the admin.
    /// </summary>
    public string Stamp(string passwordHash, long? roleId) => Hash("stamp", $"{passwordHash}|{roleId}")[..32];

    public string SuperAdminStamp => Stamp(_superAdminPassword ?? "", null);

    public bool IsSuperAdminPassword(string? password) =>
        !string.IsNullOrWhiteSpace(_superAdminPassword) && CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(password ?? "")), SHA256.HashData(Encoding.UTF8.GetBytes(_superAdminPassword)));

    public string Hash(string purpose, string value) =>
        Convert.ToHexString(HMACSHA256.HashData(Derive(purpose), Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    public string Encrypt(byte[] data, long adminId)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var result = new byte[data.Length];
        using var aes = new AesGcm(Derive("totp"), 16);
        aes.Encrypt(nonce, data, result, tag, BitConverter.GetBytes(adminId));
        return Convert.ToBase64String([.. nonce, .. tag, .. result]);
    }

    /// <summary>Null when the value was encrypted with another Jwt:Key.</summary>
    public byte[]? Decrypt(string text, long adminId)
    {
        var bytes = Convert.FromBase64String(text);
        var data = new byte[bytes.Length - 28];
        using var aes = new AesGcm(Derive("totp"), 16);
        try
        {
            aes.Decrypt(bytes.AsSpan(0, 12), bytes.AsSpan(28), bytes.AsSpan(12, 16), data, BitConverter.GetBytes(adminId));
            return data;
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
    }

    private byte[] Derive(string purpose) => HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes("vypusknyk-admin-" + purpose));
}
