using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace VypusknykPlus.Application.Services;

public interface IRemoteImages
{
    /// <summary>Downloads a photo by a link. An <see cref="ArgumentException"/> explains why it is impossible</summary>
    Task<(MemoryStream Content, string Type)> DownloadAsync(string? url, CancellationToken ct = default);
}

/// <summary>
/// The address is written by a person, and the server also reaches what is closed to the outside: the database, the storage,
/// other projects. So it connects only to public addresses, checked at the moment of connecting and after every redirect.
/// </summary>
public partial class RemoteImages(HttpClient http) : IRemoteImages
{
    private const int MaxBytes = 10 * 1024 * 1024;

    public async Task<(MemoryStream Content, string Type)> DownloadAsync(string? url, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(Direct(url?.Trim() ?? ""), UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https"))
            throw new ArgumentException("Посилання має починатися з https://");

        var content = new MemoryStream();
        try
        {
            using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) throw new ArgumentException($"Сайт із фото відповів помилкою {(int)response.StatusCode}");

            await using var body = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[81920];
            for (int read; (read = await body.ReadAsync(buffer, ct)) > 0;)
            {
                if (content.Length + read > MaxBytes) throw new ArgumentException("Фото більше за 10 МБ");
                content.Write(buffer, 0, read);
            }
        }
        catch (Exception e) when (e is HttpRequestException or IOException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new ArgumentException("Не вдалося завантажити фото за цим посиланням");
        }

        content.Position = 0;
        var type = await ImageFile.DetectAsync(content);
        return type is not null ? (content, type)
            : throw new ArgumentException("За посиланням немає фото JPG, PNG або WebP. Воно має відкриватися без входу в обліковий запис");
    }

    /// <summary>Google Drive and Dropbox give a page with the photo, not the photo itself</summary>
    public static string Direct(string url)
    {
        var drive = DriveFile().Match(url);
        if (drive.Success) return $"https://drive.google.com/uc?export=download&id={drive.Groups[1].Value}";
        return url.Contains("dropbox.com/", StringComparison.OrdinalIgnoreCase) ? url.Replace("dl=0", "dl=1") : url;
    }

    [GeneratedRegex(@"^https://drive\.google\.com/(?:file/d/|open\?(?:.*&)?id=)([\w-]+)")]
    private static partial Regex DriveFile();

    public static HttpMessageHandler CreateHandler() => new SocketsHttpHandler
    {
        UseProxy = false, UseCookies = false, MaxAutomaticRedirections = 5,
        ConnectCallback = async (context, ct) =>
        {
            var (host, port) = (context.DnsEndPoint.Host, context.DnsEndPoint.Port);
            var addresses = (await Dns.GetHostAddressesAsync(host, ct)).Where(IsPublic).ToArray();
            if (addresses.Length == 0 || port is not (80 or 443)) throw new HttpRequestException("The address is not public");

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(addresses, port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    private static readonly IPNetwork[] Closed =
    [
        .. new[] { "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24", "192.168.0.0/16", "198.18.0.0/15", "224.0.0.0/3" }
            .Select(IPNetwork.Parse),
    ];

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.AddressFamily == AddressFamily.InterNetwork
            ? !Closed.Any(n => n.Contains(address))
            // 2000::/3 is all of the public IPv6. 2002:: and 2001:0:: may hide an IPv4 address inside
            : (address.GetAddressBytes()[0] & 0xE0) == 0x20 && !address.IsIPv6Teredo && address.GetAddressBytes() is not [0x20, 0x02, ..];
    }
}
