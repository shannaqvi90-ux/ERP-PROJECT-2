using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Erp.Modules.Integrations.Webhooks;

namespace Erp.Modules.Integrations.Tests;

/// <summary>Webhook secrets and signatures: made from the deployment's key, never stored, and checkable by any receiver.</summary>
public sealed class SigningTests
{
    private static WebhookSigning With(string? key) => new(Options.Create(new IntegrationsOptions { SigningKey = key }));

    [Fact]
    public void A_secret_is_the_same_each_time_and_differs_by_workspace_subscription_version_and_key()
    {
        var (tenant, subscription) = (Guid.NewGuid(), Guid.NewGuid());
        var signing = With("key-one");
        var secret = signing.Secret(tenant, subscription, 1);
        Assert.StartsWith("whsec_", secret);
        Assert.Equal(6 + 43, secret.Length);
        Assert.Equal(secret, signing.Secret(tenant, subscription, 1));
        Assert.NotEqual(secret, signing.Secret(tenant, subscription, 2));
        Assert.NotEqual(secret, signing.Secret(Guid.NewGuid(), subscription, 1));
        Assert.NotEqual(secret, signing.Secret(tenant, Guid.NewGuid(), 1));
        Assert.NotEqual(secret, With("key-two").Secret(tenant, subscription, 1));
    }

    [Fact]
    public void Without_a_key_nothing_is_signed()
    {
        Assert.False(With(null).Configured);
        Assert.False(With("  ").Configured);
        Assert.Throws<InvalidOperationException>(() => With(null).Secret(Guid.NewGuid(), Guid.NewGuid(), 1));
    }

    [Fact]
    public void A_signature_is_the_hmac_of_the_timestamp_a_dot_and_the_body_which_a_receiver_can_check()
    {
        var body = Encoding.UTF8.GetBytes("{\"id\":\"1\"}");
        var signature = WebhookSigning.Sign("whsec_abc", 1700000000, body);
        var expected = "v1=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes("whsec_abc"), Encoding.UTF8.GetBytes("1700000000.{\"id\":\"1\"}")));
        Assert.Equal(expected, signature);
        Assert.NotEqual(signature, WebhookSigning.Sign("whsec_abc", 1700000001, body));
        Assert.NotEqual(signature, WebhookSigning.Sign("whsec_abd", 1700000000, body));
        Assert.NotEqual(signature, WebhookSigning.Sign("whsec_abc", 1700000000, Encoding.UTF8.GetBytes("{\"id\":\"2\"}")));
    }

    [Fact]
    public void The_wait_between_tries_grows_and_ends_after_eight_tries()
    {
        var waits = Enumerable.Range(1, 7).Select(n => WebhookBackoff.After(n)!.Value).ToList();
        Assert.Equal(waits.OrderBy(w => w), waits);
        Assert.Equal(7, waits.Distinct().Count());
        Assert.Equal(TimeSpan.FromMinutes(1), waits[0]);
        Assert.Null(WebhookBackoff.After(0));
        Assert.Null(WebhookBackoff.After(WebhookBackoff.MaxAttempts));
        Assert.Equal(8, WebhookBackoff.MaxAttempts);
    }
}
