using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Erp.Modules.Integrations.Webhooks;

namespace Erp.Modules.Integrations.Tests;

/// <summary>The sender's connection rules on their own: it connects only to public addresses, never follows a redirect and
/// bounds what it keeps of an answer. A listener on this machine stands in for the receiver.</summary>
public sealed class SenderTests
{
    private sealed class Production : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [Fact]
    public async Task A_delivery_never_connects_to_a_loopback_address()
    {
        // A listener that would accept: the sender must not even connect.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var accepted = listener.AcceptTcpClientAsync();
        using var sender = new WebhookSender(new AddressPolicy(Options.Create(new IntegrationsOptions()), new Production()));
        var result = await sender.SendAsync(new Uri($"https://127.0.0.1:{port}/hook"), "x.y.z", Guid.NewGuid(), 1, "v1=00", [1], TestContext.Current.CancellationToken);
        Assert.Equal("blockedAddress", result.Error);
        Assert.True(result.Permanent);
        Assert.Null(result.StatusCode);
        Assert.False(accepted.IsCompleted, "the sender connected to a loopback address");
    }

    [Theory]
    [InlineData("https://10.1.2.3/hook")]
    [InlineData("https://169.254.169.254/latest/meta-data/")]
    [InlineData("https://[::1]/hook")]
    [InlineData("https://[fd00::5]/hook")]
    public async Task A_delivery_never_connects_to_a_private_or_link_local_address(string url)
    {
        using var sender = new WebhookSender(new AddressPolicy(Options.Create(new IntegrationsOptions()), new Production()));
        var result = await sender.SendAsync(new Uri(url), "x.y.z", Guid.NewGuid(), 1, "v1=00", [1], TestContext.Current.CancellationToken);
        Assert.Equal("blockedAddress", result.Error);
    }

    [Fact]
    public async Task A_name_that_points_inward_is_refused_when_the_delivery_connects()
    {
        using var sender = new WebhookSender(new AddressPolicy(Options.Create(new IntegrationsOptions()), new Production()));
        // localhost.localdomain and ip6-localhost resolve to loopback on most systems; where the name does not resolve the answer is "unresolved": never a connection.
        var result = await sender.SendAsync(new Uri($"https://ip6-localhost:{FreePort()}/hook"), "x.y.z", Guid.NewGuid(), 1, "v1=00", [1], TestContext.Current.CancellationToken);
        Assert.Contains(result.Error, new[] { "blockedAddress", "unresolved" });
    }

    [Fact]
    public async Task A_redirect_is_reported_and_not_followed()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        receiver.Status = 302;
        var other = await WebhookReceiver.StartAsync();
        await using var _ = other;
        using var sender = new WebhookSender(new AddressPolicy(Options.Create(new IntegrationsOptions { AllowPrivateAddresses = true }), new TestingEnvironment()));
        var result = await sender.SendAsync(new Uri(receiver.Url + "/hook"), "x.y.z", Guid.NewGuid(), 1, "v1=00", [1], TestContext.Current.CancellationToken);
        Assert.Equal(302, result.StatusCode);
        Assert.Equal("redirect", result.Error);
        Assert.False(result.Delivered);
        Assert.Empty(other.Requests);
    }

    [Fact]
    public async Task Only_the_start_of_a_long_answer_is_kept_and_control_characters_are_replaced()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        receiver.Status = 500;
        receiver.Answer = "\0bad\u0001" + new string('x', 50_000);
        using var sender = new WebhookSender(new AddressPolicy(Options.Create(new IntegrationsOptions { AllowPrivateAddresses = true }), new TestingEnvironment()));
        var result = await sender.SendAsync(new Uri(receiver.Url + "/hook"), "x.y.z", Guid.NewGuid(), 1, "v1=00", [1], TestContext.Current.CancellationToken);
        Assert.Equal(500, result.StatusCode);
        Assert.True(result.Excerpt.Length <= IntegrationsDbContext.ExcerptLength);
        Assert.DoesNotContain('\0', result.Excerpt);
        Assert.DoesNotContain('\u0001', result.Excerpt);
    }

    [Fact]
    public async Task A_closed_port_is_a_connection_error_not_an_exception()
    {
        using var sender = new WebhookSender(new AddressPolicy(Options.Create(new IntegrationsOptions { AllowPrivateAddresses = true }), new TestingEnvironment()));
        var result = await sender.SendAsync(new Uri($"http://127.0.0.1:{FreePort()}/hook"), "x.y.z", Guid.NewGuid(), 1, "v1=00", [1], TestContext.Current.CancellationToken);
        Assert.Equal("connection", result.Error);
        Assert.False(result.Permanent);
    }

    private sealed class TestingEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
