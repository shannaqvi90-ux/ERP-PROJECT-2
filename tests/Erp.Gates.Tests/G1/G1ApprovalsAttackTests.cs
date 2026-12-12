using Erp.Gates.Tests.Infrastructure;
using Erp.Testing;

namespace Erp.Gates.Tests.G1;

/// <summary>
/// G1, the HTTP attack on the approvals and notifications surface alone (p13). <see cref="G1HttpIsolationTests"/>
/// attacks every endpoint of the app in shares that run for hours; this runs every phase and judgement of the
/// same attack (<see cref="IsolationAttack"/>: tenant B's own writes and reads before and during it, every tenant B
/// value in every route, query, header and body field, the answer shapes, the SQL trace) on the endpoints under
/// <c>/api/approvals/</c> and <c>/api/notifications/</c> only, in minutes. It fails when one of them leaks, changes
/// tenant B's rows, answers a server error, or is a write the gate's own generic requests cannot make succeed
/// (round 2 found the rules, the preferences and the requests' writes refused for both tenants' own bodies, which
/// the whole attack reported only after hours, as part of thousands of findings).
/// </summary>
public sealed class G1ApprovalsAttackTests(G1AttackFixture fixture) : IClassFixture<G1AttackFixture>
{
    private ErpTestEnvironment Env => fixture.Env;

    private static bool Approvals(ApiEndpoint endpoint) =>
        endpoint.Pattern.StartsWith("/api/approvals/", StringComparison.Ordinal) || endpoint.Pattern.StartsWith("/api/notifications/", StringComparison.Ordinal);

    [Fact]
    public async Task Tenant_A_cannot_reach_tenant_B_through_the_approvals_and_notifications_endpoints()
    {
        var report = await IsolationAttack.RunAsync(Env, sortedLists: l => l.Key.StartsWith("approvals.", StringComparison.Ordinal) || l.Key.StartsWith("notifications.", StringComparison.Ordinal), only: Approvals);
        foreach (var phase in report.Phases)
        {
            TestContext.Current.TestOutputHelper?.WriteLine(phase);
        }
        Assert.Equal(EndpointInventory.From(Env.Factory.Services).Count(Approvals), report.EndpointsAttacked);
        Assert.True(report.EndpointsAttacked >= Ratchet.Min("g1.approvalsEndpointsAttacked"), $"{report.EndpointsAttacked} endpoints attacked");
        var failures = new List<string>();
        if (report.Leaks.Count > 0) failures.Add($"{report.Leaks.Count} leaks:\n" + string.Join("\n", report.Leaks.Take(30)));
        if (report.Oracles.Count > 0) failures.Add($"{report.Oracles.Count} answers that tell tenant B's records apart from none:\n" + string.Join("\n", report.Oracles.Take(30)));
        if (report.ChangedTables.Count > 0) failures.Add("Tenant B rows changed during the attack in: " + string.Join(", ", report.ChangedTables));
        if (report.ServerErrors.Count > 0) failures.Add($"{report.ServerErrors.Count} server errors:\n" + string.Join("\n", report.ServerErrors.Take(20)));
        if (report.UncoveredSurfaces.Count > 0) failures.Add("Endpoint families without an isolation probe: " + string.Join(", ", report.UncoveredSurfaces));
        if (report.VictimUnsuccessfulWrites.Count > 0) failures.Add("Tenant B's own writes must succeed so their handlers run to the end; these did not:\n" + string.Join("\n", report.VictimUnsuccessfulWrites.Distinct().Take(40)));
        if (report.AttackerUnsuccessfulWrites.Count > 0) failures.Add("Tenant A's own writes must succeed; these did not:\n" + string.Join("\n", report.AttackerUnsuccessfulWrites.Distinct().Take(40)));
        if (report.BindViolations.Count > 0) failures.Add("Requests bound a tenant other than the session's:\n" + string.Join("\n", report.BindViolations.Take(20)));
        if (report.SettingViolations.Count > 0) failures.Add("Session settings changed by code other than the kernel's session:\n" + string.Join("\n", report.SettingViolations.Take(20)));
        if (report.WritableReads.Count > 0) failures.Add("Requests that only read ran in a writable transaction:\n" + string.Join("\n", report.WritableReads.Take(20)));
        if (report.TenantValueViolations.Count > 0) failures.Add("Requests whose SQL ran under another tenant:\n" + string.Join("\n", report.TenantValueViolations.Take(20)));
        Assert.True(failures.Count == 0, string.Join("\n\n", failures));
    }
}
