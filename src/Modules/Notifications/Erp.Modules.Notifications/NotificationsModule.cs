using Erp.Kernel.Audit;
using Erp.Kernel.Data;
using Erp.Kernel.Modules;
using Erp.Kernel.Shell;
using Erp.Modules.Notifications.Contracts;
using Erp.Modules.Notifications.Delivery;
using Erp.Modules.Notifications.Inbox;
using Erp.Modules.Notifications.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.Modules.Notifications;

/// <summary>
/// The shared notification service every module sends through (<see cref="INotifications"/>): an in-app
/// notification (the bell with its unread count and the Notifications screen) and an e-mail behind
/// <see cref="IMailTransport"/> (the local mail catcher in the demo and in the tests; a real mail service is a
/// paid service and a human gate). Each person chooses which kinds they receive, and where. Messages are
/// written in the recipient's language. Approvals, user invitations and password resets use it.
/// </summary>
public sealed class NotificationsModule : ErpModule
{
    public override string Name => "notifications";

    public override void Register(ModuleBuilder module)
    {
        module.Permissions([.. NotificationsPermissions.All]);
        module.DbContext<NotificationsDbContext>();
        module.Services.AddScoped<INotifications, NotificationService>();
        module.Services.TryAddSingleton<NotificationKinds>();
        module.Services.TryAddSingleton<IMailTransport, LocalMailCatcher>();
        module.Endpoints(group =>
        {
            NotificationEndpoints.Map(group);
            PreferenceEndpoints.Map(group);
            MailEndpoints.Map(group);
        });
        module.Menu(new MenuEntry("notifications.inbox", "notifications.menu.inbox", "/notifications/inbox", NotificationsPermissions.InboxRead, Order: 991, Group: "personal"));
        module.Menu(new MenuEntry("notifications.preferences", "notifications.menu.preferences", "/notifications/preferences", NotificationsPermissions.PreferencesRead, Order: 992, Group: "personal"));
        module.Menu(new MenuEntry("notifications.mail", "notifications.menu.mail", "/notifications/mail", NotificationsPermissions.MailInspect, Order: 872, Group: "settings"));
        module.AuditedRecord(new AuditRecordType("notifications.notifications", "notifications.record.notification", NotificationsPermissions.InboxRead, null));
        module.AuditedRecord(new AuditRecordType("notifications.preferences", "notifications.record.preference", NotificationsPermissions.PreferencesRead, null));
        module.AuditedRecord(new AuditRecordType("notifications.mails", "notifications.record.mail", NotificationsPermissions.MailInspect, "/notifications/mail/{id}"));
        // The full tenant export (p14). A sent e-mail is exported without its text: an invitation's or a password reset's text
        // carries a one-time sign-in link, which must never leave the service; who was sent which kind of message, when and how stays.
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<NotificationsDbContext, Notification>("notifications.notifications", "notifications.export.notifications"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<NotificationsDbContext, NotificationPreference>("notifications.preferences", "notifications.export.preferences"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<NotificationsDbContext, Mail>("notifications.mails", "notifications.export.mails", nameof(Mail.Body)));
        module.List(MailList.Create());
        module.ListRows(MailList.Key, async (services, request, http, cancellationToken) =>
            (await MailEndpoints.PageAsync(services.GetRequiredService<NotificationsDbContext>(), services.GetRequiredService<ModuleCatalog>(), request, http, cancellationToken)).Map(r => (object)r));
        module.Seeder<NotificationsSeeder>();
        // The module's own kind: the welcome a new workspace's first notification list shows.
        module.NotificationKinds(new NotificationKind("notifications.welcome", "notification.kind.notifications.welcome", "notification.kind.notifications.welcome.description", DefaultEmail: false));
    }
}

/// <summary>One in-app notification, for one user. Texts are kept in both languages.</summary>
public sealed class Notification : TenantEntity
{
    public Guid UserId { get; set; }

    public string Kind { get; set; } = "";

    public string TitleEn { get; set; } = "";

    public string TitleAr { get; set; } = "";

    public string BodyEn { get; set; } = "";

    public string BodyAr { get; set; } = "";

    public string? Link { get; set; }

    public string? RecordType { get; set; }

    public Guid? RecordId { get; set; }

    /// <summary>When the user opened or dismissed it; null while unread.</summary>
    public DateTimeOffset? ReadAt { get; set; }
}

/// <summary>A user's choice for one kind of notification (a kind with no row follows the kind's defaults).</summary>
public sealed class NotificationPreference : TenantEntity
{
    public Guid UserId { get; set; }

    public string Kind { get; set; } = "";

    public bool InApp { get; set; } = true;

    public bool Email { get; set; }
}

/// <summary>An e-mail the workspace sent (kept by the local mail catcher).</summary>
public sealed class Mail : TenantEntity
{
    public Guid? RecipientUserId { get; set; }

    public string ToAddress { get; set; } = "";

    public string Language { get; set; } = "en";

    public string Subject { get; set; } = "";

    public string Body { get; set; } = "";

    public string Kind { get; set; } = "";

    /// <summary><see cref="MailStatus"/>.</summary>
    public string Status { get; set; } = MailStatus.Caught;

    /// <summary>Where it went (<see cref="IMailTransport.Name"/>).</summary>
    public string Transport { get; set; } = "";

    public string? ErrorText { get; set; }
}

public static class MailStatus
{
    /// <summary>Kept by the local mail catcher; nothing left the machine.</summary>
    public const string Caught = "caught";

    public const string Sent = "sent";

    public const string Failed = "failed";

    public static readonly IReadOnlyList<string> All = [Caught, Sent, Failed];
}

public sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options, ITenantContext? tenant = null) : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "notifications";

    public const int KindLength = 72;
    public const int TitleLength = 300;
    public const int BodyLength = 4000;
    public const int LinkLength = 300;
    public const int SubjectLength = 300;
    public const int AddressLength = 254;

    protected override string Schema => SchemaName;

    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationPreference> Preferences => Set<NotificationPreference>();
    public DbSet<Mail> Mails => Set<Mail>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Notification>(e =>
        {
            e.ToTable("notifications", t =>
            {
                t.HasCheckConstraint("ck_notifications_kind", "kind ~ '^[a-z][a-zA-Z0-9]+\\.[a-z][a-zA-Z0-9]+$'");
                t.HasCheckConstraint("ck_notifications_link", "link IS NULL OR link LIKE '/%'");
            });
            e.Property(x => x.Kind).HasMaxLength(KindLength);
            e.Property(x => x.TitleEn).HasMaxLength(TitleLength);
            e.Property(x => x.TitleAr).HasMaxLength(TitleLength);
            e.Property(x => x.BodyEn).HasMaxLength(BodyLength);
            e.Property(x => x.BodyAr).HasMaxLength(BodyLength);
            e.Property(x => x.Link).HasMaxLength(LinkLength);
            e.Property(x => x.RecordType).HasMaxLength(KindLength);
            // The bell: a user's newest first, and their unread ones.
            e.HasIndex(x => new { x.TenantId, x.UserId, x.CreatedAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.UserId, x.Kind, x.Id });
            e.HasIndex(x => new { x.TenantId, x.UserId, x.ReadAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.UserId, x.TitleEn, x.Id });
            e.HasIndex(x => new { x.TenantId, x.RecordType, x.RecordId });
            // The list's sortable columns, each ending in the id (keyset paging seeks, never sorts).
            e.HasIndex(x => new { x.TenantId, x.TitleEn, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Kind, x.Id });
            e.HasIndex(x => new { x.TenantId, x.CreatedAt, x.Id });
            e.HasIndex(x => new { x.TitleEn, x.TitleAr, x.BodyEn, x.BodyAr }, "ix_notifications_search").HasMethod("gin").HasOperators("gin_trgm_ops", "gin_trgm_ops", "gin_trgm_ops", "gin_trgm_ops");
        });

        modelBuilder.Entity<NotificationPreference>(e =>
        {
            e.ToTable("preferences", t => t.HasCheckConstraint("ck_preferences_kind", "kind ~ '^[a-z][a-zA-Z0-9]+\\.[a-z][a-zA-Z0-9]+$'"));
            e.Property(x => x.Kind).HasMaxLength(KindLength);
            e.HasIndex(x => new { x.TenantId, x.UserId, x.Kind }).IsUnique();
        });

        modelBuilder.Entity<Mail>(e =>
        {
            e.ToTable("mails", t =>
            {
                t.HasCheckConstraint("ck_mails_status", "status IN ('caught', 'sent', 'failed')");
                t.HasCheckConstraint("ck_mails_language", "language IN ('en', 'ar')");
            });
            e.Property(x => x.ToAddress).HasMaxLength(AddressLength);
            e.Property(x => x.Language).HasMaxLength(2);
            e.Property(x => x.Subject).HasMaxLength(SubjectLength);
            e.Property(x => x.Body).HasColumnType("text");
            e.Property(x => x.Kind).HasMaxLength(KindLength);
            e.Property(x => x.Status).HasMaxLength(10);
            e.Property(x => x.Transport).HasMaxLength(40);
            e.Property(x => x.ErrorText).HasMaxLength(TitleLength);
            e.HasIndex(x => new { x.TenantId, x.CreatedAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.ToAddress, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Subject, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Kind, x.Id });
            e.HasIndex(x => new { x.TenantId, x.Status, x.Id });
            e.HasIndex(x => new { x.Subject, x.ToAddress }, "ix_mails_search").HasMethod("gin").HasOperators("gin_trgm_ops", "gin_trgm_ops");
        });
    }
}

internal sealed class NotificationsDbContextDesignFactory : IDesignTimeDbContextFactory<NotificationsDbContext>
{
    public NotificationsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<NotificationsDbContext>();
        DataRegistration.ConfigureNpgsql(options, "Host=localhost;Database=design", NotificationsDbContext.SchemaName);
        return new NotificationsDbContext(options.Options);
    }
}
