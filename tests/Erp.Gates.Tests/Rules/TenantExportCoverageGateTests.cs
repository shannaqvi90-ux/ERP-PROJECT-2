using System.Text.RegularExpressions;
using Erp.Gates.Tests.Infrastructure;
using Erp.Kernel.ImportExport;
using Erp.Kernel.Localization;
using Erp.Kernel.Modules;
using Erp.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Gates.Tests.Rules;

/// <summary>
/// Owner decision #44 (p14, round 6): the full tenant export holds ALL of the tenant's data, the audit trail included. Every module that
/// owns tenant data contributes its part (<c>ModuleBuilder.ExportRecord</c>); a table that a module leaves out says so with
/// <c>ModuleBuilder.ExportOmitted</c> and a reason (secret, derived, written elsewhere). This gate fails when a table with a
/// <c>tenant_id</c> is in neither list, so a table a later piece adds can never be missed by the export.
/// </summary>
public sealed class TenantExportCoverageGateTests(GateFixture fixture)
{
    private ErpTestEnvironment Env => fixture.Env;

    private static readonly Regex SecretColumn = new("password|secret|token|hash|salt|credential|private", RegexOptions.IgnoreCase);

    [Fact]
    public async Task Every_tenant_table_is_in_a_modules_export_contribution_or_reviewed_as_left_out()
    {
        var catalog = Env.Factory.Services.GetRequiredService<ModuleCatalog>();
        await using var admin = await Env.OpenAdminAsync();
        var tenantTables = (await DbCatalog.TenantTablesAsync(admin)).Select(t => t.Qualified).ToHashSet(StringComparer.Ordinal);
        var exported = catalog.ExportRecordTypes.Select(t => t.Table).ToList();
        var omitted = catalog.ExportOmissions.ToList();

        var neither = tenantTables.Where(t => !exported.Contains(t) && omitted.All(o => o.Table != t)).OrderBy(t => t, StringComparer.Ordinal).ToList();
        Assert.True(neither.Count == 0,
            "Tenant tables in no module's full-export contribution and not reviewed as left out (add ModuleBuilder.ExportRecord or ModuleBuilder.ExportOmitted in the owning module): " + string.Join(", ", neither));

        var unknown = exported.Concat(omitted.Select(o => o.Table)).Where(t => !tenantTables.Contains(t)).ToList();
        Assert.True(unknown.Count == 0, "Export entries for tables that have no tenant_id (stale or misspelt): " + string.Join(", ", unknown));

        Assert.True(exported.Count == exported.Distinct().Count(), "A table is contributed twice.");
        var both = exported.Intersect(omitted.Select(o => o.Table)).ToList();
        Assert.True(both.Count == 0, "Tables both contributed and left out: " + string.Join(", ", both));

        foreach (var o in omitted)
        {
            Assert.Contains(o.Kind, ExportOmissionKinds.All);
            Assert.True(o.Reason.Length >= 20, $"{o.Table}: the reason for leaving it out is too short");
        }
        // Only credentials and live sign-in state may be left out for being secret; no business table hides behind that kind.
        var secret = omitted.Where(o => o.Kind == ExportOmissionKinds.Secret).Select(o => o.Table).ToList();
        Assert.All(secret, t => Assert.StartsWith("identity.", t));

        Assert.True(tenantTables.Count >= Ratchet.Min("rules.exportCoveredTables"),
            $"{tenantTables.Count} tenant tables covered; ratchet minimum {Ratchet.Min("rules.exportCoveredTables")}");
    }

    [Fact]
    public void The_audit_trail_and_the_numbering_registers_are_in_the_export()
    {
        var catalog = Env.Factory.Services.GetRequiredService<ModuleCatalog>();
        var tables = catalog.ExportRecordTypes.Select(t => t.Table).ToHashSet();
        foreach (var required in new[] { "audit.entries", "numbering.counters", "numbering.issued_numbers", "tenancy.tenants", "tenancy.user_workplaces",
            "jobs.jobs", "jobs.job_attempts", "jobs.schedules", "customfields.field_values", "importexport.import_sessions" })
        {
            Assert.Contains(required, tables);
        }
    }

    [Fact]
    public void Every_contributed_kind_has_a_label_in_both_languages_and_writes_no_secret_column()
    {
        var catalog = Env.Factory.Services.GetRequiredService<ModuleCatalog>();
        var strings = Env.Factory.Services.GetRequiredService<StringCatalog>();
        var problems = new List<string>();
        var columns = 0;
        foreach (var type in catalog.ExportRecordTypes)
        {
            var en = strings.Get(type.LabelKey, "en");
            var ar = strings.Get(type.LabelKey, "ar");
            if (en == type.LabelKey || string.IsNullOrWhiteSpace(en))
            {
                problems.Add($"{type.Table}: no English label '{type.LabelKey}'");
            }
            if (ar == type.LabelKey || !Regex.IsMatch(ar, "\\p{IsArabic}"))
            {
                problems.Add($"{type.Table}: no Arabic label '{type.LabelKey}'");
            }
            foreach (var column in type.Columns)
            {
                columns++;
                if (SecretColumn.IsMatch(column))
                {
                    problems.Add($"{type.Table}.{column}: looks like a secret; leave it out of the contribution");
                }
            }
            if (type.Columns.Count != type.Columns.Distinct(StringComparer.Ordinal).Count())
            {
                problems.Add($"{type.Table}: duplicate column names");
            }
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.True(columns >= Ratchet.Min("rules.exportColumnsChecked"), $"{columns} export columns checked; ratchet minimum {Ratchet.Min("rules.exportColumnsChecked")}");
    }
}
