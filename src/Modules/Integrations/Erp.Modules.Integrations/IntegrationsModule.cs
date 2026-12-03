using Erp.Kernel.Audit;
using Erp.Kernel.Data;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Kernel.Shell;
using Erp.Modules.Integrations.Contracts;
using Erp.Modules.Integrations.Seeding;
using Erp.Modules.Integrations.Tokens;
using Erp.Modules.Integrations.Webhooks;
using Erp.Modules.Jobs.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Integrations;

/// <summary>
/// Integrations (p15): what lets other software act for a workspace. API tokens are session tokens
/// that carry a chosen subset of their maker's permissions, can be revoked, and are audited; webhooks
/// send signed, retried and logged events to the HTTPS addresses a workspace registers, never to a
/// private or loopback address. The interactive API reference is the web app's own screen over the
/// kernel's OpenAPI document.
/// </summary>
public sealed class IntegrationsModule : ErpModule
{
    public override string Name => "integrations";

    public override void Register(ModuleBuilder module)
    {
        module.Permissions([.. IntegrationsPermissions.All]);
        module.DbContext<IntegrationsDbContext>();
        module.Services.AddOptions<IntegrationsOptions>().Bind(module.Configuration.GetSection("Erp:Integrations"));
        module.Services.TryAddSingleton(TimeProvider.System);
        module.Services.AddSingleton<WebhookSigning>();
        module.Services.AddSingleton<AddressPolicy>();
        module.Services.AddSingleton<WebhookSender>();
        module.Services.AddScoped<WebhookEvents>();
        module.Services.AddScoped<IWebhookEvents>(sp => sp.GetRequiredService<WebhookEvents>());
        // An API token narrows its session's permissions to the ones it was made with.
        module.Services.AddScoped<ApiTokenScope>();
        module.Services.AddScoped<ISessionPrefetch>(sp => sp.GetRequiredService<ApiTokenScope>());
        module.Services.AddScoped<ISessionPermissionScope>(sp => sp.GetRequiredService<ApiTokenScope>());
        module.Services.AddJobType<WebhookDeliveryJob>(WebhookDeliveryJob.Type);
        module.Services.AddWebhookEvent(new WebhookEventType(WebhookEventKinds.Ping, "webhook.event.integrations.webhook.ping",
            null, "integrations.webhook", "/api/integrations/webhooks/{id}"));
        module.Endpoints(group =>
        {
            TokenEndpoints.Map(group);
            WebhookEndpoints.Map(group);
            DeliveryEndpoints.Map(group);
        });
        module.Menu(new MenuEntry("integrations.tokens", "integrations.menu.tokens", "/integrations/tokens", IntegrationsPermissions.TokensRead, Order: 935, Group: "settings"));
        module.Menu(new MenuEntry("integrations.webhooks", "integrations.menu.webhooks", "/integrations/webhooks", IntegrationsPermissions.WebhooksRead, Order: 936, Group: "settings"));
        module.Menu(new MenuEntry("integrations.deliveries", "integrations.menu.deliveries", "/integrations/deliveries", IntegrationsPermissions.DeliveriesRead, Order: 937, Group: "settings"));
        module.Menu(new MenuEntry("integrations.api", "integrations.menu.api", "/integrations/api", IntegrationsPermissions.TokensRead, Order: 938, Group: "settings"));
        module.AuditedRecord(new AuditRecordType("integrations.api_tokens", "integrations.record.token", IntegrationsPermissions.TokensRead, "/integrations/tokens/{id}"));
        module.AuditedRecord(new AuditRecordType("integrations.webhook_subscriptions", "integrations.record.webhook", IntegrationsPermissions.WebhooksRead, "/integrations/webhooks/{id}"));
        module.AuditedRecord(new AuditRecordType("integrations.webhook_deliveries", "integrations.record.delivery", IntegrationsPermissions.DeliveriesRead, "/integrations/deliveries/{id}"));
        module.AuditedRecord(new AuditRecordType("integrations.webhook_attempts", "integrations.record.attempt", IntegrationsPermissions.DeliveriesRead, null));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<IntegrationsDbContext, ApiToken>("integrations.api_tokens", "integrations.export.tokens", nameof(ApiToken.TokenHint)));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<IntegrationsDbContext, WebhookSubscription>("integrations.webhook_subscriptions", "integrations.export.webhooks", nameof(WebhookSubscription.SecretVersion)));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<IntegrationsDbContext, WebhookDelivery>("integrations.webhook_deliveries", "integrations.export.deliveries"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<IntegrationsDbContext, WebhookAttempt>("integrations.webhook_attempts", "integrations.export.attempts"));
        module.List(TokensList.Create());
        module.List(WebhooksList.Create());
        module.List(DeliveriesList.Create());
        module.ListRows(IntegrationsLists.Tokens, async (services, request, http, cancellationToken) =>
            (await TokenEndpoints.PageAsync(services.GetRequiredService<IntegrationsDbContext>(), services.GetRequiredService<ModuleCatalog>(), request, http, cancellationToken)).Map(r => (object)r));
        module.ListRows(IntegrationsLists.Webhooks, async (services, request, http, cancellationToken) =>
            (await WebhookEndpoints.PageAsync(services.GetRequiredService<IntegrationsDbContext>(), services.GetRequiredService<ModuleCatalog>(), request, http, cancellationToken)).Map(r => (object)r));
        module.ListRows(IntegrationsLists.Deliveries, async (services, request, http, cancellationToken) =>
            (await DeliveryEndpoints.PageAsync(services.GetRequiredService<IntegrationsDbContext>(), services.GetRequiredService<ModuleCatalog>(), request, http, cancellationToken)).Map(r => (object)r));
        module.IsolationProbe<IntegrationsIsolationProbe>();
        module.Seeder<IntegrationsSeeder>();
    }
}

/// <summary>Settings under <c>Erp:Integrations</c>.</summary>
public sealed class IntegrationsOptions
{
    /// <summary>The deployment's key the webhook signing secrets are made from (a secret per subscription is
    /// derived from it, never stored). Every process that serves the API or runs the job worker needs the same key.</summary>
    public string? SigningKey { get; set; }

    /// <summary>Testing environment only: let webhook addresses reach loopback and private networks and use
    /// plain http, so tests can deliver to a local receiver. Refused to start in any other environment.</summary>
    public bool AllowPrivateAddresses { get; set; }
}

/// <summary>
/// An API token: a long-lived session of its maker that holds only <see cref="Permissions"/>. The session
/// (identity's own table) carries the secret; this row names the token, says what it may do and when it
/// ends. Revoking sets <see cref="RevokedAt"/> and ends the session.
/// </summary>
public sealed class ApiToken : TenantEntity
{
    public string Name { get; set; } = "";

    /// <summary>The user who made it; every call acts as them, narrowed to <see cref="Permissions"/>.</summary>
    public Guid UserId { get; set; }

    /// <summary>The identity session the token's secret belongs to.</summary>
    public Guid SessionId { get; set; }

    public string[] Permissions { get; set; } = [];

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>The last four characters of the secret in lower case, to tell tokens apart (lower case so the hint is not a value whose letter case changes how a list reads it).</summary>
    public string TokenHint { get; set; } = "";
}

/// <summary>A registered webhook address and the events it wants.</summary>
public sealed class WebhookSubscription : TenantEntity
{
    public string Name { get; set; } = "";

    public string Url { get; set; } = "";

    /// <summary>Event keys (<see cref="WebhookEventType.Key"/>).</summary>
    public string[] Events { get; set; } = [];

    public bool IsActive { get; set; } = true;

    /// <summary>The signing secret is derived from the deployment's key and this number; rotating adds one.</summary>
    public int SecretVersion { get; set; } = 1;
}

/// <summary>One event for one subscription, and how sending it went.</summary>
public sealed class WebhookDelivery : TenantEntity
{
    public Guid SubscriptionId { get; set; }

    /// <summary>The event's id: the same for every subscription that gets it and for a replay.</summary>
    public Guid EventId { get; set; }

    public string EventType { get; set; } = "";

    public string RecordType { get; set; } = "";

    public Guid RecordId { get; set; }

    /// <summary>The JSON sent.</summary>
    public string Payload { get; set; } = "{}";

    /// <summary><see cref="DeliveryStatus"/>.</summary>
    public string Status { get; set; } = DeliveryStatus.Pending;

    public int Attempts { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }

    public int? LastStatusCode { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset? DeliveredAt { get; set; }

    /// <summary>The delivery this one sends again, or null.</summary>
    public Guid? ReplayOf { get; set; }
}

/// <summary>One try to send a delivery: when, how long, what came back. Written once, never changed.</summary>
public sealed class WebhookAttempt : TenantEntity
{
    public Guid DeliveryId { get; set; }

    public int Number { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public int DurationMs { get; set; }

    public int? StatusCode { get; set; }

    /// <summary>A stable code when the try failed before an answer (<c>blockedAddress</c>, <c>timeout</c>, <c>connection</c>, <c>redirect</c>, ...).</summary>
    public string? Error { get; set; }

    /// <summary>The first part of the answer's body (at most <see cref="IntegrationsDbContext.ExcerptLength"/> characters).</summary>
    public string ResponseExcerpt { get; set; } = "";
}

/// <summary>Where a delivery stands.</summary>
public static class DeliveryStatus
{
    public const string Pending = "pending";
    public const string Retrying = "retrying";
    public const string Delivered = "delivered";
    public const string Failed = "failed";

    public static readonly IReadOnlyList<string> All = [Pending, Retrying, Delivered, Failed];
}

public sealed class IntegrationsDbContext(DbContextOptions<IntegrationsDbContext> options, ITenantContext? tenant = null) : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "integrations";

    public const int NameLength = 120;
    public const int UrlLength = 500;
    public const int ExcerptLength = 1000;
    public const int ErrorLength = 80;

    protected override string Schema => SchemaName;

    public DbSet<ApiToken> Tokens => Set<ApiToken>();
    public DbSet<WebhookSubscription> Subscriptions => Set<WebhookSubscription>();
    public DbSet<WebhookDelivery> Deliveries => Set<WebhookDelivery>();
    public DbSet<WebhookAttempt> Attempts => Set<WebhookAttempt>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ApiToken>(e =>
        {
            e.ToTable("api_tokens");
            e.Property(x => x.Name).HasMaxLength(NameLength);
            e.Property(x => x.TokenHint).HasMaxLength(8);
            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.SessionId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Name, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ExpiresAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.RevokedAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.CreatedAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.UserId, x.Id });
            e.HasIndex(x => new { x.Name }, "ix_api_tokens_search").HasMethod("gin").HasOperators("gin_trgm_ops");
        });

        modelBuilder.Entity<WebhookSubscription>(e =>
        {
            e.ToTable("webhook_subscriptions", t =>
            {
                t.HasCheckConstraint("ck_webhook_subscriptions_url", "url ~ '^https?://'");
                t.HasCheckConstraint("ck_webhook_subscriptions_events", "cardinality(events) BETWEEN 1 AND 100");
            });
            e.Property(x => x.Name).HasMaxLength(NameLength);
            e.Property(x => x.Url).HasMaxLength(UrlLength);
            e.HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Name, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Url, x.Id });
            e.HasIndex(x => new { x.TenantId, x.IsActive, x.Id });
            e.HasIndex(x => new { x.TenantId, x.CreatedAt, x.Id });
            e.HasIndex(x => new { x.Name, x.Url }, "ix_webhook_subscriptions_search").HasMethod("gin").HasOperators("gin_trgm_ops", "gin_trgm_ops");
        });

        modelBuilder.Entity<WebhookDelivery>(e =>
        {
            e.ToTable("webhook_deliveries", t =>
            {
                t.HasCheckConstraint("ck_webhook_deliveries_status", "status IN ('pending', 'retrying', 'delivered', 'failed')");
                t.HasCheckConstraint("ck_webhook_deliveries_attempts", "attempts BETWEEN 0 AND 20");
            });
            e.Property(x => x.EventType).HasMaxLength(80);
            e.Property(x => x.RecordType).HasMaxLength(80);
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.Property(x => x.Status).HasMaxLength(12);
            e.Property(x => x.LastError).HasMaxLength(ErrorLength);
            e.HasIndex(x => new { x.TenantId, x.CreatedAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.EventType, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Status, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Attempts, x.Id });
            e.HasIndex(x => new { x.TenantId, x.LastStatusCode, x.Id });
            e.HasIndex(x => new { x.TenantId, x.DeliveredAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.SubscriptionId, x.Id });
            e.HasIndex(x => new { x.TenantId, x.EventId });
            e.HasIndex(x => new { x.EventType, x.RecordType }, "ix_webhook_deliveries_search").HasMethod("gin").HasOperators("gin_trgm_ops", "gin_trgm_ops");
            e.HasOne<WebhookSubscription>().WithMany().HasForeignKey(x => new { x.TenantId, x.SubscriptionId })
                .HasPrincipalKey(s => new { s.TenantId, s.Id }).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WebhookAttempt>(e =>
        {
            e.ToTable("webhook_attempts");
            e.Property(x => x.Error).HasMaxLength(ErrorLength);
            e.Property(x => x.ResponseExcerpt).HasMaxLength(ExcerptLength);
            e.HasIndex(x => new { x.TenantId, x.DeliveryId, x.Number }).IsUnique();
            e.HasOne<WebhookDelivery>().WithMany().HasForeignKey(x => new { x.TenantId, x.DeliveryId })
                .HasPrincipalKey(d => new { d.TenantId, d.Id }).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

internal sealed class IntegrationsDbContextDesignFactory : IDesignTimeDbContextFactory<IntegrationsDbContext>
{
    public IntegrationsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<IntegrationsDbContext>();
        DataRegistration.ConfigureNpgsql(options, "Host=localhost;Database=design", IntegrationsDbContext.SchemaName);
        return new IntegrationsDbContext(options.Options);
    }
}
