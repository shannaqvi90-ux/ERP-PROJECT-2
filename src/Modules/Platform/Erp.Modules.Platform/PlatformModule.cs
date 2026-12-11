using Erp.Kernel.Audit;
using Erp.Kernel.Data;
using Erp.Kernel.ImportExport;
using Erp.Kernel.Modules;
using Erp.Kernel.Shell;
using Erp.Modules.Platform.Contracts;
using Erp.Modules.Platform.Endpoints;
using Erp.Modules.Platform.Licences;
using Erp.Modules.Platform.Plans;
using Erp.Modules.Platform.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Platform;

/// <summary>
/// Modules, plans and the tenant lifecycle (p17). Each tenant has one plan record: the plan it is
/// on, which switchable modules are on, the limits (active users, file storage), its state (active,
/// suspended, closing) and, when the plan comes from a signed licence file, the licence. The kernel
/// reads it through <see cref="ITenantPlanSource"/> to make a module that is off disappear for the
/// tenant; the limits are checked through <see cref="IPlanLimits"/> before anything is written.
/// Tenants see what they have (read only); platform operators change it with the
/// <c>platform</c> command (<see cref="PlatformCommand"/>).
/// </summary>
public sealed class PlatformModule : ErpModule
{
    public override string Name => "platform";

    public override void Register(ModuleBuilder module)
    {
        module.Permissions([.. PlatformPermissions.All]);
        module.DbContext<PlatformDbContext>();
        module.Services.AddScoped<TenantPlanSource>();
        module.Services.AddScoped<ITenantPlanSource>(sp => sp.GetRequiredService<TenantPlanSource>());
        module.Services.AddScoped<ISessionPrefetch>(sp => sp.GetRequiredService<TenantPlanSource>());
        module.Services.AddScoped<IPlanLimits, PlanLimits>();
        module.Services.AddSingleton<PlanCatalog>();
        module.Services.AddScoped<IPlanUsageReader, PlanUsageReader>();
        module.Services.AddScoped<PlanService>();
        module.Services.AddSingleton<LicenceVerifier>();
        module.Services.AddSingleton<Operators.WorkspacePurge>();
        module.Endpoints(PlatformEndpoints.Map);
        module.Menu(new MenuEntry("platform.plan", "platform.menu.plan", "/platform/plan", PlatformPermissions.PlanRead, Order: 910, Group: "settings"));
        module.AuditedRecord(new AuditRecordType("platform.tenant_plans", "platform.record.plan", PlatformPermissions.PlanRead, null));
        // The full tenant export (p14) holds the workspace's plan record.
        module.ExportRecord(PlatformExport.Type);
        module.Seeder<PlatformSeeder>();
        module.Command(PlatformCommand.Definition);
    }
}

/// <summary>
/// The plan of one tenant (one record per tenant). Written only by platform operators (the
/// <c>platform</c> command), never through the tenant's own API.
/// </summary>
public sealed class TenantPlan : TenantEntity
{
    /// <summary>A key of <see cref="PlanCatalog"/>, or <c>licence</c> when a signed licence file sets the plan.</summary>
    public string PlanKey { get; set; } = PlanCatalog.Starter;

    /// <summary>Names of the switchable modules that are on, in registration order.</summary>
    public string[] Modules { get; set; } = [];

    /// <summary>Active users the plan allows; null: no limit.</summary>
    public int? MaxUsers { get; set; }

    /// <summary>Bytes of attached files the plan allows; null: no limit.</summary>
    public long? MaxStorageBytes { get; set; }

    /// <summary><see cref="PlanState"/>.</summary>
    public string State { get; set; } = PlanState.Active;

    /// <summary>When the tenant was closed; null while it is not closing.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>The tenant's data is kept until this moment after a close, then deleted. A statutory period set by the
    /// owner (never chosen by the product); null while the tenant is not closing.</summary>
    public DateTimeOffset? RetentionUntil { get; set; }

    /// <summary><see cref="PlanSource"/>.</summary>
    public string Source { get; set; } = PlanSource.Operator;

    public string? LicenceId { get; set; }
    public string? LicenceHolder { get; set; }
    public DateTimeOffset? LicenceValidUntil { get; set; }
    public int? LicenceGraceDays { get; set; }
}

public static class PlanState
{
    public const string Active = "active";
    public const string Suspended = "suspended";
    public const string Closing = "closing";
    public static readonly IReadOnlyList<string> All = [Active, Suspended, Closing];
}

public static class PlanSource
{
    public const string Operator = "operator";
    public const string Licence = "licence";
}

public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options, ITenantContext? tenant = null) : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "platform";

    protected override string Schema => SchemaName;

    public DbSet<TenantPlan> Plans => Set<TenantPlan>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TenantPlan>(e =>
        {
            e.ToTable("tenant_plans", t =>
            {
                t.HasCheckConstraint("ck_tenant_plans_state", "state IN ('active', 'suspended', 'closing')");
                t.HasCheckConstraint("ck_tenant_plans_source", "source IN ('operator', 'licence')");
                t.HasCheckConstraint("ck_tenant_plans_max_users", "max_users IS NULL OR max_users >= 0");
                t.HasCheckConstraint("ck_tenant_plans_max_storage", "max_storage_bytes IS NULL OR max_storage_bytes >= 0");
                t.HasCheckConstraint("ck_tenant_plans_closing", "(state = 'closing') = (retention_until IS NOT NULL)");
            });
            e.Property(x => x.PlanKey).HasMaxLength(40);
            e.Property(x => x.Modules).HasColumnType("text[]");
            e.Property(x => x.State).HasMaxLength(12);
            e.Property(x => x.Source).HasMaxLength(12);
            e.Property(x => x.LicenceId).HasMaxLength(80);
            e.Property(x => x.LicenceHolder).HasMaxLength(80);
            // One plan per tenant.
            e.HasIndex(x => x.TenantId).IsUnique();
        });
    }
}

/// <summary>The plan record's part of the full tenant export (p14).</summary>
internal static class PlatformExport
{
    public static readonly IReadOnlyList<string> Columns =
    [
        "id", "planKey", "modules", "maxUsers", "maxStorageBytes", "state", "closedAt", "retentionUntil", "source",
        "licenceId", "licenceHolder", "licenceValidUntil", "licenceGraceDays", "createdAt", "createdBy", "updatedAt", "updatedBy",
    ];

    public static ExportRecordType Type { get; } = new("platform.tenant_plans", "resource.platform.plan", Columns, RowsAsync);

    private static async IAsyncEnumerable<ExportRecord> RowsAsync(IServiceProvider services, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<PlatformDbContext>();
        // One plan per tenant; row-level security limits the read to the workspace.
        var plans = await db.Plans.AsNoTracking().OrderBy(p => p.Id).ToListAsync(cancellationToken);
        foreach (var p in plans)
        {
            yield return new ExportRecord(p.Id,
            [
                p.Id, p.PlanKey, string.Join(",", p.Modules), p.MaxUsers, p.MaxStorageBytes, p.State, p.ClosedAt, p.RetentionUntil, p.Source,
                p.LicenceId, p.LicenceHolder, p.LicenceValidUntil, p.LicenceGraceDays, p.CreatedAt, p.CreatedBy, p.UpdatedAt, p.UpdatedBy,
            ]);
        }
    }
}

internal sealed class PlatformDbContextDesignFactory : IDesignTimeDbContextFactory<PlatformDbContext>
{
    public PlatformDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>();
        DataRegistration.ConfigureNpgsql(options, "Host=localhost;Database=design", PlatformDbContext.SchemaName);
        return new PlatformDbContext(options.Options);
    }
}
