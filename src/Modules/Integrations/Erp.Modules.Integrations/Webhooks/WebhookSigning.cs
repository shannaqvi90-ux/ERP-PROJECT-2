using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Integrations.Webhooks;

/// <summary>
/// Signing secrets and signatures. A subscription's secret is never stored: it is made from the
/// deployment's key (<c>Erp:Integrations:SigningKey</c>), the workspace, the subscription and the secret's
/// version, so it can be shown when made or rotated, and the sender (the web app or the job worker, with
/// the same key) can sign without reading a secret from the database. A signature is HMAC-SHA256 over
/// <c>{timestamp}.{body}</c> with the secret, sent as <c>X-Erp-Signature: v1=&lt;hex&gt;</c> beside the
/// timestamp in <c>X-Erp-Timestamp</c> (seconds since 1970), so a receiver can refuse old replays.
/// </summary>
internal sealed class WebhookSigning(IOptions<IntegrationsOptions> options)
{
    public const string SecretPrefix = "whsec_";

    public bool Configured => !string.IsNullOrWhiteSpace(options.Value.SigningKey);

    private byte[] Key => SHA256.HashData(Encoding.UTF8.GetBytes(options.Value.SigningKey
        ?? throw new InvalidOperationException("Erp:Integrations:SigningKey is not set.")));

    /// <summary>The secret of a subscription at a version: <c>whsec_</c> and 43 base64url characters.</summary>
    public string Secret(Guid tenantId, Guid subscriptionId, int version)
    {
        var mac = HMACSHA256.HashData(Key, Encoding.UTF8.GetBytes($"webhook-secret|{tenantId:N}|{subscriptionId:N}|{version}"));
        return SecretPrefix + Convert.ToBase64String(mac).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>The signature header value for a body sent at a moment.</summary>
    public static string Sign(string secret, long timestamp, ReadOnlySpan<byte> body)
    {
        var prefix = Encoding.ASCII.GetBytes(timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
        var message = new byte[prefix.Length + body.Length];
        prefix.CopyTo(message, 0);
        body.CopyTo(message.AsSpan(prefix.Length));
        return "v1=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), message));
    }
}
