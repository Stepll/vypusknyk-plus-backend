using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using VypusknykPlus.Application.Services;
using IPNetwork = Microsoft.AspNetCore.HttpOverrides.IPNetwork;

namespace VypusknykPlus.Api.Infrastructure;

/// <summary>
/// Limits per IP address for the endpoints worth abusing. Reading the catalogue is not limited:
/// the shop pages are rendered on Vercel, so many buyers come from the same few addresses.
/// The numbers leave room for a whole school or a mobile operator behind one address.
/// </summary>
public static class RateLimits
{
    public const string Login = "login", Mail = "mail", Order = "order", Promo = "promo", Lookup = "lookup", Assistant = "assistant";

    private static readonly IPNetwork[] PrivateNetworks =
    [
        new(IPAddress.Parse("127.0.0.0"), 8), new(IPAddress.Parse("10.0.0.0"), 8),
        new(IPAddress.Parse("172.16.0.0"), 12), new(IPAddress.Parse("192.168.0.0"), 16),
    ];

    public static void AddRateLimits(this IServiceCollection services)
    {
        // nginx and Docker reach the API from a private address; nobody else may tell us whose request it is
        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
            o.ForwardLimit = 1;
            foreach (var network in PrivateNetworks) o.KnownNetworks.Add(network);
        });

        services.AddRateLimiter(o =>
        {
            Add(o, Login, 30, TimeSpan.FromMinutes(5));
            Add(o, Mail, 20, TimeSpan.FromHours(1));
            Add(o, Order, 30, TimeSpan.FromMinutes(10));
            Add(o, Promo, 20, TimeSpan.FromMinutes(10));
            Add(o, Lookup, 240, TimeSpan.FromMinutes(1));
            // Everybody who uses the same assistant comes from the few addresses of its vendor
            Add(o, Assistant, 600, TimeSpan.FromMinutes(1));

            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (context, ct) =>
            {
                var http = context.HttpContext;
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait))
                    http.Response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString();
                http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("RateLimits")
                    .LogWarning("Too many requests to {Path} from {Ip}", http.Request.Path, http.Connection.RemoteIpAddress);
                await http.Response.WriteAsJsonAsync(new { status = 429, message = TooManyRequestsException.Text }, ct);
            };
        });
    }

    private static void Add(RateLimiterOptions options, string policy, int limit, TimeSpan window) =>
        options.AddPolicy(policy, http => ClientKey(http.Connection.RemoteIpAddress) is { } key
            ? RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = window })
            : RateLimitPartition.GetNoLimiter(""));

    /// <summary>For people: an IPv4 address without the ::ffff: prefix, an IPv6 one as it is.</summary>
    public static string? Readable(IPAddress? ip) => (ip is { IsIPv4MappedToIPv6: true } ? ip.MapToIPv4() : ip)?.ToString();

    /// <summary>
    /// Null when the buyer's address is unknown (the proxy did not pass it on): one limit for everybody would close the shop.
    /// IPv6 is limited by /64, one customer owns that many addresses.
    /// </summary>
    public static string? ClientKey(IPAddress? ip)
    {
        if (ip is null || IPAddress.IsLoopback(ip)) return null;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (PrivateNetworks.Any(n => n.Contains(ip))) return null;
        return ip.AddressFamily == AddressFamily.InterNetworkV6
            ? Convert.ToHexString(ip.GetAddressBytes(), 0, 8)
            : ip.ToString();
    }
}
