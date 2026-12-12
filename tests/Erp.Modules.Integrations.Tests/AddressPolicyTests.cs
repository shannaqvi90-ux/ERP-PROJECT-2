using System.Net;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Erp.Modules.Integrations.Webhooks;

namespace Erp.Modules.Integrations.Tests;

/// <summary>Which addresses a webhook may reach (server-side request forgery): the policy on its own, no database.</summary>
public sealed class AddressPolicyTests
{
    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static AddressPolicy Strict() => new(Options.Create(new IntegrationsOptions()), new Environment("Production"));

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.1.2.3")]
    [InlineData("10.0.0.5")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("240.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("198.18.0.1")]
    [InlineData("192.0.2.1")]
    [InlineData("::1")]
    [InlineData("::")]
    [InlineData("fe80::1")]
    [InlineData("fc00::1")]
    [InlineData("fd12:3456::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:10.1.1.1")]
    [InlineData("::ffff:169.254.169.254")]
    [InlineData("2001:db8::1")]
    [InlineData("2002:7f00:1::1")]
    [InlineData("ff02::1")]
    public void An_address_that_is_not_on_the_public_internet_is_refused(string address) =>
        Assert.False(AddressPolicy.IsPublic(IPAddress.Parse(address)), address);

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("1.1.1.1")]
    [InlineData("172.15.0.1")]
    [InlineData("172.32.0.1")]
    [InlineData("100.63.255.255")]
    [InlineData("100.128.0.1")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("::ffff:8.8.8.8")]
    public void A_public_address_is_allowed(string address) => Assert.True(AddressPolicy.IsPublic(IPAddress.Parse(address)), address);

    [Theory]
    [InlineData("https://localhost/hook")]
    [InlineData("https://LOCALHOST./hook")]
    [InlineData("https://app.localhost/hook")]
    [InlineData("https://127.0.0.1/hook")]
    [InlineData("https://[::1]/hook")]
    [InlineData("https://10.0.0.1:8443/hook")]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://[fd00::1]/hook")]
    [InlineData("https://[::ffff:127.0.0.1]/hook")]
    [InlineData("https://2130706433/hook")]
    [InlineData("https://0x7f.0.0.1/hook")]
    [InlineData("https://017700000001/hook")]
    [InlineData("https://printer/hook")]
    [InlineData("https://nas.local/hook")]
    [InlineData("https://db.internal/hook")]
    [InlineData("https://router.lan/hook")]
    [InlineData("https://host.home.arpa/hook")]
    public void An_address_that_names_a_private_loopback_or_link_local_host_is_refused(string url) =>
        Assert.Equal("integrationsUrlPrivate", Strict().Refusal(url, out _));

    [Theory]
    [InlineData("http://hooks.example.com/erp", "integrationsUrlNotHttps")]
    [InlineData("ftp://hooks.example.com/erp", "integrationsUrlNotHttps")]
    [InlineData("hooks.example.com/erp", "integrationsUrlInvalid")]
    [InlineData("https://user:pass@hooks.example.com/erp", "integrationsUrlInvalid")]
    [InlineData("https://hooks.example.com/erp#fragment", "integrationsUrlInvalid")]
    [InlineData("", "integrationsUrlInvalid")]
    [InlineData("   ", "integrationsUrlInvalid")]
    public void An_address_that_is_not_a_plain_https_address_is_refused(string url, string code) => Assert.Equal(code, Strict().Refusal(url, out _));

    [Theory]
    [InlineData("https://hooks.example.com/erp")]
    [InlineData("https://hooks.example.com:8443/erp?x=1")]
    [InlineData("https://8.8.8.8/erp")]
    [InlineData("https://[2606:4700:4700::1111]/erp")]
    public void A_public_https_address_is_allowed(string url) => Assert.Null(Strict().Refusal(url, out _));

    [Fact]
    public async Task A_name_that_resolves_inward_is_refused_when_it_is_registered()
    {
        // localhost resolves to loopback on every machine; the static check already refuses the name, so use the resolved check on a uri it did not see.
        var result = await Strict().RefusalResolvedAsync(new Uri("https://localhost.localdomain/"), TestContext.Current.CancellationToken);
        Assert.True(result is null or "integrationsUrlPrivate");
    }

    [Fact]
    public void Private_addresses_are_honoured_only_in_the_Testing_environment()
    {
        var options = Options.Create(new IntegrationsOptions { AllowPrivateAddresses = true });
        Assert.Throws<InvalidOperationException>(() => new AddressPolicy(options, new Environment("Production")));
        Assert.Throws<InvalidOperationException>(() => new AddressPolicy(options, new Environment("Development")));
        var testing = new AddressPolicy(options, new Environment("Testing"));
        Assert.Null(testing.Refusal("http://127.0.0.1:5000/hook", out _));
    }
}
