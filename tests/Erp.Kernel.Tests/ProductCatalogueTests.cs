using Erp.Kernel.Hosting;
using Erp.Kernel.Modules;
using Microsoft.AspNetCore.Builder;

namespace Erp.Kernel.Tests;

/// <summary>
/// A module declares the keys of a catalogue it ships to every workspace (notification kinds, job
/// types) with <see cref="ModuleBuilder.Catalogue"/>; the catalogue of modules hands them out with
/// the other keys the product defines (<see cref="ModuleCatalog.ProductKeys"/>), which the
/// tenant-isolation gate does not take as one tenant's data.
/// </summary>
public sealed class ProductCatalogueTests
{
    private static ModuleCatalog Register(params ErpModule[] modules)
    {
        var host = WebApplication.CreateSlimBuilder();
        host.Configuration["ConnectionStrings:App"] = "Host=localhost;Username=erp_app;Password=x;Database=erp";
        host.AddErpPlatform(modules);
        return (ModuleCatalog)host.Services.Single(s => s.ServiceType == typeof(ModuleCatalog)).ImplementationInstance!;
    }

    private sealed class KindsModule(string name, params string[] keys) : ErpModule
    {
        public override string Name => "kinds";

        public override void Register(ModuleBuilder module)
        {
            module.Permissions("kinds.preferences.read");
            module.Catalogue(name, keys);
        }
    }

    [Fact]
    public void A_declared_catalogue_and_the_permission_keys_are_product_keys()
    {
        var catalog = Register(new KindsModule("kinds.notificationKinds", "kinds.invitation", "kinds.approvalDue"));
        var catalogue = Assert.Single(catalog.Catalogues);
        Assert.Equal("kinds.notificationKinds", catalogue.Name);
        Assert.Equal(["kinds.invitation", "kinds.approvalDue"], catalogue.Keys);
        Assert.Contains("kinds.invitation", catalog.ProductKeys);
        Assert.Contains("kinds.approvalDue", catalog.ProductKeys);
        Assert.Contains("kinds.preferences.read", catalog.ProductKeys);
        Assert.DoesNotContain("kinds.notificationKinds", catalog.ProductKeys);
    }

    [Theory]
    [InlineData("notificationKinds")]
    [InlineData("other.notificationKinds")]
    [InlineData("kinds.")]
    public void A_catalogue_is_named_after_its_module(string name)
    {
        var error = Assert.ThrowsAny<Exception>(() => Register(new KindsModule(name, "kinds.invitation")));
        Assert.Contains("must be named 'kinds.<catalogue>'", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_catalogue_without_keys_or_with_a_blank_key_is_refused()
    {
        Assert.Contains("needs keys", Assert.ThrowsAny<Exception>(() => Register(new KindsModule("kinds.notificationKinds"))).ToString(), StringComparison.Ordinal);
        Assert.Contains("needs keys", Assert.ThrowsAny<Exception>(() => Register(new KindsModule("kinds.notificationKinds", "kinds.a", " "))).ToString(), StringComparison.Ordinal);
    }
}
