using Erp.Modules.Integrations.Webhooks;

namespace Erp.Modules.Integrations.Tests;

/// <summary>The ids the integrations isolation probe attacks: every id of tenant B's own integrations rows, tenant B itself,
/// and a spread of B's other ids; every id when B's own rows are unknown.</summary>
public sealed class ProbeTargetTests
{
    [Fact]
    public void Every_own_id_and_the_tenant_are_attacked_with_a_spread_of_the_other_ids()
    {
        var own = Enumerable.Range(0, 25).Select(_ => Guid.NewGuid()).ToList();
        var others = Enumerable.Range(0, 5000).Select(_ => Guid.NewGuid()).ToList();
        var tenant = Guid.NewGuid();
        var all = others.Take(2500).Concat(own).Concat(others.Skip(2500)).ToList();

        var targets = IntegrationsIsolationProbe.TargetIds(own, all, tenant, ownKnown: true);

        Assert.All(own, id => Assert.Contains(id, targets));
        Assert.Contains(tenant, targets);
        var spread = targets.Where(others.Contains).ToList();
        Assert.Equal(IntegrationsIsolationProbe.OtherIds, spread.Count);
        // Taken across the whole set, not the first ids read: some from each half.
        Assert.Contains(spread, id => others.IndexOf(id) < 2500);
        Assert.Contains(spread, id => others.IndexOf(id) >= 2500);
        Assert.Equal(targets.Count, targets.Distinct().Count());
    }

    [Fact]
    public void A_small_set_is_attacked_whole()
    {
        var own = new[] { Guid.NewGuid() };
        var others = Enumerable.Range(0, 10).Select(_ => Guid.NewGuid()).ToList();
        var tenant = Guid.NewGuid();
        var targets = IntegrationsIsolationProbe.TargetIds(own, [.. others, .. own], tenant, ownKnown: true);
        Assert.Equal(12, targets.Count);
    }

    [Fact]
    public void Without_tenant_B_s_own_rows_every_id_is_attacked()
    {
        var all = Enumerable.Range(0, 3000).Select(_ => Guid.NewGuid()).ToList();
        var tenant = Guid.NewGuid();
        var targets = IntegrationsIsolationProbe.TargetIds([], all, tenant, ownKnown: false);
        Assert.Equal(3001, targets.Count);
    }

    [Fact]
    public void Row_ids_are_read_from_a_list_page()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        Assert.Equal([a, b], IntegrationsIsolationProbe.RowIds($$"""{"items":[{"id":"{{a}}","webhookName":"x"},{"id":"{{b}}"},{"name":"no id"}],"total":3}"""));
        Assert.Empty(IntegrationsIsolationProbe.RowIds("""{"title":"not a page"}"""));
    }
}
