using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Integrations.Webhooks;

/// <summary>
/// Which addresses a webhook may be sent to (server-side request forgery): HTTPS only, a host name or a
/// public IP address, never a private, loopback, link-local, carrier-grade NAT, multicast, reserved or
/// documentation range (IPv4, IPv6 and IPv6 forms that carry an IPv4 address), never a name that is only
/// local (<c>localhost</c>, <c>*.local</c>, <c>*.internal</c>, a name with no dot), never an address with a
/// user name or password. The same check runs when the address is registered and again, on the addresses
/// the name resolves to, each time a delivery connects (<see cref="WebhookSender"/>), so a name that later
/// points inward is refused too.
/// </summary>
internal sealed class AddressPolicy
{
    private readonly bool _allowPrivate;

    public AddressPolicy(IOptions<IntegrationsOptions> options, IHostEnvironment environment)
    {
        _allowPrivate = options.Value.AllowPrivateAddresses;
        if (_allowPrivate && !environment.IsEnvironment("Testing"))
        {
            throw new InvalidOperationException("Erp:Integrations:AllowPrivateAddresses is only honoured in the Testing environment.");
        }
    }

    /// <summary>Testing only: private addresses and plain http are allowed (a local receiver).</summary>
    public bool AllowPrivate => _allowPrivate;

    /// <summary>The problem code of an address that may not be registered, or null.</summary>
    public string? Refusal(string? url, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(url) || url.Length > IntegrationsDbContext.UrlLength || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var parsed))
        {
            return "integrationsUrlInvalid";
        }
        uri = parsed;
        if (parsed.Scheme != Uri.UriSchemeHttps && !(_allowPrivate && parsed.Scheme == Uri.UriSchemeHttp))
        {
            return "integrationsUrlNotHttps";
        }
        if (parsed.UserInfo.Length > 0 || parsed.Fragment.Length > 0)
        {
            return "integrationsUrlInvalid";
        }
        if (_allowPrivate)
        {
            return null;
        }
        var host = parsed.IdnHost.TrimEnd('.').ToLowerInvariant();
        if (IPAddress.TryParse(host.Trim('[', ']'), out var literal))
        {
            return IsPublic(literal) ? null : "integrationsUrlPrivate";
        }
        // Numeric forms the URL parser did not read as an address (0x7f.1, 2130706433) are not names either.
        if (host.All(c => char.IsAsciiDigit(c) || c is '.' or 'x' or 'X') || !host.Contains('.') || host == "localhost" ||
            host.EndsWith(".localhost", StringComparison.Ordinal) || host.EndsWith(".local", StringComparison.Ordinal) ||
            host.EndsWith(".internal", StringComparison.Ordinal) || host.EndsWith(".lan", StringComparison.Ordinal) ||
            host.EndsWith(".home.arpa", StringComparison.Ordinal))
        {
            return "integrationsUrlPrivate";
        }
        return null;
    }

    /// <summary>The same check on the addresses the host name resolves to now (a name that points inward is refused when it is
    /// registered, not only when a delivery connects). A name that does not resolve is accepted: it may exist later, and every
    /// delivery checks again.</summary>
    public async Task<string?> RefusalResolvedAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (_allowPrivate || IPAddress.TryParse(uri.IdnHost.Trim('[', ']'), out _))
        {
            return null;
        }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(uri.IdnHost, limit.Token);
            return addresses.Any(a => !IsPublic(a)) ? "integrationsUrlPrivate" : null;
        }
        catch (Exception exception) when (exception is SocketException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>True when an address is one of the public internet's.</summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var (a, b, c) = (bytes[0], bytes[1], bytes[2]);
            return !(a == 0 || a == 10 || a == 127 || a >= 224
                || (a == 100 && b is >= 64 and <= 127)
                || (a == 169 && b == 254)
                || (a == 172 && b is >= 16 and <= 31)
                || (a == 192 && b == 0 && c is 0 or 2)
                || (a == 192 && b == 168)
                || (a == 192 && b == 88 && c == 99)
                || (a == 198 && b is 18 or 19)
                || (a == 198 && b == 51 && c == 100)
                || (a == 203 && b == 0 && c == 113));
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.Equals(IPAddress.IPv6Loopback) || address.Equals(IPAddress.IPv6None) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal ||
                address.IsIPv6Multicast || address.IsIPv6Teredo)
            {
                return false;
            }
            // Unique local fc00::/7; the discard range 100::/64; documentation 2001:db8::/32; 6to4 2002::/16 and NAT64 64:ff9b::/96 carry an IPv4 address.
            if ((bytes[0] & 0xFE) == 0xFC || (bytes[0] == 0x01 && bytes[1] == 0x00 && bytes[2..8].All(x => x == 0)) ||
                (bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0d && bytes[3] == 0xb8) || (bytes[0] == 0x20 && bytes[1] == 0x02) ||
                (bytes[0] == 0x00 && bytes[1] == 0x64 && bytes[2] == 0xff && bytes[3] == 0x9b))
            {
                return false;
            }
            return true;
        }
        return false;
    }
}
