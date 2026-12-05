using Erp.Gates.Tests.Infrastructure;
using Erp.Kernel.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Gates.Tests.SelfTests;

/// <summary>
/// A key the product defines for every workspace is not a tenant marker (p13 r1: G1HttpIsolationTests
/// reported 8,924 findings on GET /api/notifications/preferences with tenant B's "marker"
/// identity.invitation, a notification kind's code that every tenant's answer holds). The keys come
/// from the running app's registrations (<see cref="ModuleCatalog.ProductKeys"/>), not a list of
/// strings in the gate, and a real leak of tenant B's data on the same answer is still caught.
/// </summary>
public sealed class ProductKeyMarkerSelfTests(GateFixture fixture)
{
    private const string Kind = "identity.invitation";
    private const string VictimEmail = "fatima.alhashimi@tenant-b-gate.example";
    private const string VictimName = "Fatima Al-Hashimi (Tenant B)";

    private static string Preferences(params string[] extra) =>
        "{\"items\":[{\"kind\":\"" + Kind + "\",\"email\":true,\"inApp\":false},{\"kind\":\"contacts.contacts.read\",\"email\":false,\"inApp\":true}" +
        string.Concat(extra.Select(e => ",{\"kind\":\"other\",\"note\":\"" + e + "\"}")) + "]}";

    [Fact]
    public void A_product_key_is_left_out_of_the_markers_and_a_real_leak_on_the_same_answer_is_still_caught()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal) { Kind, "contacts.contacts.read" };
        var markers = VictimValues.LeaveOutProductKeys([Kind, " Identity.Invitation ", VictimEmail, VictimName, Kind + " for " + VictimName, "contacts.contacts.read"], keys, out var leftOut);
        Assert.Equal(3, leftOut);
        Assert.Equal([VictimEmail, VictimName, Kind + " for " + VictimName], markers);

        var search = new MarkerSearch(markers);
        // Tenant A's own preferences: every kind of the catalogue, no tenant B data.
        Assert.Null(search.Find(Preferences()));
        // The same answer carrying tenant B's e-mail or name: caught.
        Assert.Equal(VictimEmail, search.Find(Preferences(VictimEmail)));
        Assert.Equal(VictimName, search.Find(Preferences(VictimName)));

        // Without the product keys left out, the catalogue key alone would be "found" in tenant A's own answer.
        Assert.Equal(Kind, new MarkerSearch([Kind, VictimEmail]).Find(Preferences()));
    }

    [Fact]
    public void The_product_keys_are_the_running_apps_registrations()
    {
        var catalog = fixture.Env.Factory.Services.GetRequiredService<ModuleCatalog>();
        var keys = catalog.ProductKeys;
        Assert.NotEmpty(keys);
        Assert.All(catalog.Permissions, p => Assert.Contains(p.Key, keys));
        Assert.All(catalog.Lists, l => Assert.Contains(l.Key, keys));
        Assert.All(catalog.Catalogues.SelectMany(c => c.Keys), k => Assert.Contains(k, keys));
        // No tenant's text: no e-mail address, no seeded tenant code or canary among them.
        Assert.DoesNotContain(keys, k => k.Contains('@', StringComparison.Ordinal));
        Assert.DoesNotContain(keys, k => k.Contains(fixture.Env.TenantB.Code, StringComparison.OrdinalIgnoreCase));
    }
}
