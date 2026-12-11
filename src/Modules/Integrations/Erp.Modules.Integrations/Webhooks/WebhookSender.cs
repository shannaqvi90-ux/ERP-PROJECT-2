using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Erp.Modules.Integrations.Webhooks;

/// <summary>What one try to deliver came to.</summary>
/// <param name="StatusCode">The HTTP status, or null when no answer came.</param>
/// <param name="Error">A stable code when no answer came (<c>blockedAddress</c>, <c>unresolved</c>, <c>timeout</c>, <c>connection</c>, <c>tls</c>) or the answer was a redirect (<c>redirect</c>).</param>
internal sealed record SendResult(int? StatusCode, string? Error, string Excerpt, int DurationMs)
{
    public bool Delivered => StatusCode is >= 200 and < 300;

    /// <summary>Trying again cannot help: the address is not one a webhook may reach.</summary>
    public bool Permanent => Error == "blockedAddress";
}

/// <summary>
/// Sends one webhook request. The connection goes only to an address the name resolves to that
/// <see cref="AddressPolicy.IsPublic"/> allows, and to that very address (the name is resolved once, here, so a
/// name cannot answer a public address to the check and a private one to the connection); no proxy is used,
/// redirects are not followed (a redirect to an inner address would be the same forgery), and the wait and
/// the part of the answer kept are bounded.
/// </summary>
internal sealed class WebhookSender : IDisposable
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private const int MaxExcerptBytes = 4096;

    private readonly AddressPolicy _policy;
    private readonly HttpClient _client;

    public WebhookSender(AddressPolicy policy)
    {
        _policy = policy;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            ConnectTimeout = Timeout,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectCallback = ConnectAsync,
        };
        _client = new HttpClient(handler, disposeHandler: true) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host;
        IPAddress[] addresses;
        try
        {
            addresses = IPAddress.TryParse(host.Trim('[', ']'), out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, cancellationToken);
        }
        catch (SocketException)
        {
            throw new WebhookConnectException("unresolved");
        }
        if (addresses.Length == 0)
        {
            throw new WebhookConnectException("unresolved");
        }
        // Every address the name resolves to must be public: one inner address among them refuses the name.
        if (!_policy.AllowPrivate && addresses.Any(a => !AddressPolicy.IsPublic(a)))
        {
            throw new WebhookConnectException("blockedAddress");
        }
        Exception? last = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception exception) when (exception is SocketException)
            {
                socket.Dispose();
                last = exception;
            }
        }
        throw new WebhookConnectException("connection", last);
    }

    public async Task<SendResult> SendAsync(Uri url, string eventKey, Guid deliveryId, long timestamp, string signature, byte[] body, CancellationToken cancellationToken)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        int Elapsed() => (int)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new("application/json") { CharSet = "utf-8" };
        request.Headers.TryAddWithoutValidation("User-Agent", "Bizora-Webhooks/1");
        request.Headers.TryAddWithoutValidation("X-Erp-Event", eventKey);
        request.Headers.TryAddWithoutValidation("X-Erp-Delivery", deliveryId.ToString());
        request.Headers.TryAddWithoutValidation("X-Erp-Timestamp", timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation("X-Erp-Signature", signature);
        try
        {
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var status = (int)response.StatusCode;
            var excerpt = await ReadExcerptAsync(response, timeout.Token);
            return new SendResult(status, status is >= 300 and < 400 ? "redirect" : null, excerpt, Elapsed());
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new SendResult(null, "timeout", "", Elapsed());
        }
        catch (HttpRequestException exception)
        {
            var code = Find<WebhookConnectException>(exception)?.Code ?? (Find<System.Security.Authentication.AuthenticationException>(exception) is not null ? "tls" : "connection");
            return new SendResult(null, code, "", Elapsed());
        }
    }

    private static T? Find<T>(Exception exception) where T : Exception
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            if (e is T found)
            {
                return found;
            }
        }
        return null;
    }

    private static async Task<string> ReadExcerptAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[MaxExcerptBytes];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken);
            if (n == 0) break;
            read += n;
        }
        var text = Encoding.UTF8.GetString(buffer, 0, read);
        // Control characters out: the excerpt is shown on screens and kept in a text column.
        text = new string(text.Select(c => char.IsControl(c) && c is not ('\n' or '\t') ? ' ' : c).ToArray()).Replace("\0", " ", StringComparison.Ordinal);
        return text.Length > IntegrationsDbContext.ExcerptLength ? text[..IntegrationsDbContext.ExcerptLength] : text;
    }

    public void Dispose() => _client.Dispose();
}

internal sealed class WebhookConnectException(string code, Exception? inner = null) : IOException(code, inner)
{
    public string Code { get; } = code;
}
