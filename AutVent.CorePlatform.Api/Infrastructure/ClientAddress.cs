using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace AutVent.CorePlatform.Api.Infrastructure;

/// <summary>
/// Who is really calling. The website and admin site call this API from their own servers, so without help
/// every visitor looks like one address and they all share one rate limit. Those sites send the visitor's
/// address plus a shared secret; the address is believed only when the secret matches.
/// Set ClientAddress:SharedSecret here and CLIENT_ADDRESS_SECRET on the sites to the same random value.
/// </summary>
public sealed class ClientAddressMiddleware
{
    public const string AddressHeader = "X-AutVent-Client-Address";
    public const string KeyHeader = "X-AutVent-Client-Key";
    private const int MinSecretBytes = 32;
    private static readonly object VouchedItem = new();

    private readonly RequestDelegate _next;
    private readonly byte[]? _secretHash;

    public ClientAddressMiddleware(RequestDelegate next, IConfiguration configuration, ILogger<ClientAddressMiddleware> logger)
    {
        _next = next;
        var secret = configuration["ClientAddress:SharedSecret"]?.Trim() ?? "";
        if (Encoding.UTF8.GetByteCount(secret) >= MinSecretBytes)
            _secretHash = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        else
            logger.LogWarning(
                "ClientAddress:SharedSecret is missing or shorter than {Min} bytes, so visitors coming through the website share one rate limit.",
                MinSecretBytes);
    }

    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Request.Headers;
        if (_secretHash is not null
            && IPAddress.TryParse(headers[AddressHeader].ToString(), out var address)
            && CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(headers[KeyHeader].ToString())), _secretHash))
        {
            context.Connection.RemoteIpAddress = address;
            context.Items[VouchedItem] = true;
        }
        // Nothing further down should see or log the secret.
        headers.Remove(KeyHeader);
        headers.Remove(AddressHeader);
        return _next(context);
    }

    /// <summary>True when our own site told us this visitor's address, so the address is one visitor (or one network).</summary>
    public static bool IsVouched(HttpContext context) => context.Items.ContainsKey(VouchedItem);

    /// <summary>The caller's address for counting. IPv6 is cut to its /64, because one person holds a whole /64.</summary>
    public static string Key(HttpContext? context)
    {
        var address = context?.Connection.RemoteIpAddress;
        if (address is null) return "unknown";
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return address.ToString();
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }
}
