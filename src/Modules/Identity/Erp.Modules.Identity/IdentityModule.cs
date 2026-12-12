using System.Text.RegularExpressions;
using Erp.Kernel.Audit;
using Erp.Kernel.Data;
using Erp.Kernel.Hosting;
using Erp.Kernel.Lists;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Kernel.Shell;
using Erp.Modules.Identity.Auth;
using Erp.Modules.Identity.Contracts;
using Erp.Modules.Notifications.Contracts;
using Erp.Modules.Identity.Roles;
using Erp.Modules.Identity.Seeding;
using Erp.Modules.Identity.Users;
using Erp.Modules.Tenancy.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Identity;

/// <summary>Users, roles, permissions granted by roles, sign-in and sessions.</summary>
public sealed class IdentityModule : ErpModule
{
    public override string Name => "identity";

    public override void Register(ModuleBuilder module)
    {
        module.Permissions([.. IdentityPermissions.All]);
        module.DbContext<IdentityDbContext>();
        module.Services.AddOptions<AuthOptions>().Bind(module.Configuration.GetSection("Erp:Auth"));
        module.Services.AddScoped<ISessionResolver, SessionResolver>();
        module.Services.AddScoped<Erp.Modules.Platform.Contracts.IPlanUsage, ActiveUsersUsage>();
        module.Services.AddScoped<SessionGrants>();
        module.Services.AddScoped<ISessionPermissionScope>(sp => sp.GetRequiredService<SessionGrants>());
        module.Services.AddScoped<ISessionCompanyGrants>(sp => sp.GetRequiredService<SessionGrants>());
        module.Services.AddScoped<ISessionPrefetch>(sp => sp.GetRequiredService<SessionGrants>());
        module.Services.AddScoped<SignInService>();
        module.Services.AddScoped<IApiSessions, Auth.ApiSessions>();
        module.Services.AddSingleton<TrustedDevices>();
        module.Services.AddSingleton<ClientAddresses>();
        module.Services.AddSingleton<Auth.Passkeys.PasskeyChallenges>();
        module.Services.AddScoped<SessionPayload>();
        module.Services.AddScoped<IUserDirectory, UserDirectory>();
        // The e-mails identity sends through the shared notification service: required (the person cannot switch them off) and e-mail only
        // (an invited person has not signed in, a person whose password was reset cannot).
        module.NotificationKinds(
            new NotificationKind(IdentityNotifications.Invitation, "notification.kind.identity.invitation", "notification.kind.identity.invitation.description", Required: true, InApp: false),
            new NotificationKind(IdentityNotifications.PasswordReset, "notification.kind.identity.passwordReset", "notification.kind.identity.passwordReset.description", Required: true, InApp: false));
        module.Endpoints("auth", AuthEndpoints.Map);
        module.Endpoints(group =>
        {
            UserEndpoints.Map(group);
            UserBulkEndpoints.Map(group);
            RoleEndpoints.Map(group);
            ProfileEndpoints.Map(group);
            DeviceApprovalEndpoints.Map(group);
            Auth.Passkeys.PasskeyEndpoints.Map(group);
        });
        module.Menu(new MenuEntry("identity.users", "identity.menu.users", "/identity/users", IdentityPermissions.UsersRead, Order: 800, Group: "settings"));
        module.Menu(new MenuEntry("identity.roles", "identity.menu.roles", "/identity/roles", IdentityPermissions.RolesRead, Order: 810, Group: "settings"));
        module.Menu(new MenuEntry("identity.me", "identity.menu.me", "/identity/me", IdentityPermissions.ProfileUpdate, Order: 990, Group: "personal"));
        module.List(UsersList.Create());
        module.List(RolesList.Create());
        // The audit trail shows these records' history to whoever may read them.
        module.AuditedRecord(new AuditRecordType("identity.users", "identity.record.user", IdentityPermissions.UsersRead, "/identity/users/{id}"));
        module.AuditedRecord(new AuditRecordType("identity.roles", "identity.record.role", IdentityPermissions.RolesRead, "/identity/roles/{id}"));
        module.AuditedRecord(new AuditRecordType("identity.user_roles", "identity.record.userRole", IdentityPermissions.UsersRead));
        module.AuditedRecord(new AuditRecordType("identity.user_company_roles", "identity.record.userCompanyRole", IdentityPermissions.UsersRead));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<IdentityDbContext, User>("identity.users", "identity.export.users"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<IdentityDbContext, Role>("identity.roles", "identity.export.roles"));
        // Files can be attached to these records (p11): read with the record's read permission, added and deleted with its update
        // permission, and only where the record itself may be changed: identity's own record rules, the same refusals as the
        // record's own edit (critic p11 round 5; docs/decisions/p03-identity-file-write-rules.md).
        module.AttachmentRecord(Erp.Kernel.Attachments.AttachmentEntities.For<IdentityDbContext, User, string>("identity.users", "identity.menu.users", IdentityPermissions.UsersRead, IdentityPermissions.UsersUpdate, "/api/identity/users", e => e.Email,
            writeRule: IdentityFileRules.UserRefusalAsync));
        module.AttachmentRecord(Erp.Kernel.Attachments.AttachmentEntities.For<IdentityDbContext, Role, string>("identity.roles", "identity.menu.roles", IdentityPermissions.RolesRead, IdentityPermissions.RolesUpdate, "/api/identity/roles", e => e.NameEn,
            writeRule: IdentityFileRules.RoleRefusalAsync));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<IdentityDbContext, UserRole>("identity.user_roles", "identity.export.userRoles"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<IdentityDbContext, UserCompanyRole>("identity.user_company_roles", "identity.export.userCompanyRoles"));
        module.ExportOmitted("identity.user_credentials", Erp.Kernel.ImportExport.ExportOmissionKinds.Secret, "Password hashes and recovery secrets; a workspace that moves sets new passwords, and the export holds the users.");
        module.ExportOmitted("identity.sessions", Erp.Kernel.ImportExport.ExportOmissionKinds.Secret, "Live sign-in tokens of devices; they expire by themselves and must never leave the service.");
        module.ExportOmitted("identity.passkeys", Erp.Kernel.ImportExport.ExportOmissionKinds.Secret, "Public keys bound to this service's domain; they cannot be used elsewhere, and the person registers a new one.");
        module.ExportOmitted("identity.sign_in_attempts", Erp.Kernel.ImportExport.ExportOmissionKinds.Secret, "Rolling counters of recent sign-in attempts used for rate limits; the audit trail keeps the sign-in history.");
        // A credential's id is its user's: its history (password set, changed, expired) opens with the user.
        module.AuditedRecord(new AuditRecordType("identity.user_credentials", "identity.record.credential", IdentityPermissions.UsersRead, "/identity/users/{id}"));
        // Sessions and passkeys tell where, from what and how a person signs in: the sign-in history's permission.
        module.AuditedRecord(new AuditRecordType("identity.sessions", "identity.record.session", IdentityPermissions.SignInsRead));
        module.AuditedRecord(new AuditRecordType("identity.passkeys", "identity.record.passkey", IdentityPermissions.SignInsRead));
        // Reports print both lists exactly as their screens show them, and run users by role.
        module.ListRows(UsersList.Key, async (services, request, http, cancellationToken) =>
            (await UserEndpoints.PageAsync(services.GetRequiredService<IdentityDbContext>(), services.GetRequiredService<ModuleCatalog>(), request, http, cancellationToken)).Map(r => (object)r));
        module.ListRows(RolesList.Key, async (services, request, http, cancellationToken) =>
            (await RoleEndpoints.PageAsync(services.GetRequiredService<IdentityDbContext>(), services.GetRequiredService<ModuleCatalog>(), request, http, cancellationToken)).Map(r => (object)r));
        module.Report<Reports.UsersByRoleReport>(Reports.UsersByRoleReport.Definition);
        module.Report<Reports.RoleSummaryReport>(Reports.RoleSummaryReport.Definition);
        module.Seeder<IdentitySeeder>();
        module.Seeder<IdentityCompanyRoleSeeder>();
    }
}

public sealed class User : TenantEntity
{
    public string Email { get; set; } = "";

    /// <summary>Lower-case, trimmed e-mail used for sign-in lookups.</summary>
    public string EmailNormalized { get; set; } = "";
    public string DisplayName { get; set; } = "";

    /// <summary>The name written in Arabic, shown on Arabic screens when given (the display name otherwise).</summary>
    public string? DisplayNameAr { get; set; }

    /// <summary>en or ar.</summary>
    public string Language { get; set; } = "en";

    /// <summary>Digits on Arabic screens: latn (0123) or arab (٠١٢٣). See <see cref="Erp.Kernel.Localization.NumeralSystems"/>.</summary>
    public string Numerals { get; set; } = "latn";

    /// <summary>The look this user chose for their screens: system, light, dark or hc (high contrast). Null until
    /// the user has chosen one (the screen then follows the system).</summary>
    public string? Theme { get; set; }

    /// <summary>How dense lists and forms are for this user: compact or comfortable. Null until chosen.</summary>
    public string? Density { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? LastSignInAt { get; set; }

    /// <summary>When an administrator last cleared this account's sign-in pauses. Failed attempts
    /// before it no longer count.</summary>
    public DateTimeOffset? SignInUnblockedAt { get; set; }

    /// <summary>A device the user (signed in elsewhere) or an administrator let sign in to this
    /// account: the SHA-256 of the device code that device's sign-in screen showed
    /// (<see cref="Auth.DeviceApprovals"/>). While it holds, that one browser is a client of its own
    /// on this account, apart from the shared address it arrives from; its first sign-in uses it up.</summary>
    public byte[]? DeviceApprovalHash { get; set; }

    /// <summary>Until when <see cref="DeviceApprovalHash"/> holds.</summary>
    public DateTimeOffset? DeviceApprovalUntil { get; set; }

    /// <summary>How many roles the user holds in one company (rows of <see cref="UserCompanyRole"/>
    /// in every company, kept by a database trigger). An administrator sees only the rows of the
    /// companies they work in; comparing with this tells whether the user holds roles elsewhere.</summary>
    public int CompanyRoleCount { get; set; }
}

/// <summary>
/// A user's password, kept apart from the user so the application role can write it but never read
/// it back (column privileges: no SELECT on <c>password_hash</c>). Only the reviewed sign-in
/// function reads it. Never load this entity with a query; insert it, update it with
/// <c>ExecuteUpdate</c>, and select only <see cref="MustChange"/>, <see cref="ExpiresAt"/> and
/// <see cref="ChangedAt"/>.
/// </summary>
public sealed class UserCredential : ITenantOwned
{
    /// <summary>The user's id (one credential per user).</summary>
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string PasswordHash { get; set; } = "";

    /// <summary>A one-time set-up code (invitation or reset): the next sign-in must choose a new
    /// password.</summary>
    public bool MustChange { get; set; }

    /// <summary>When a set-up code stops working; null for an ordinary password.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
    public Guid? ChangedBy { get; set; }
}

/// <summary>
/// One sign-in attempt on an account: the sign-in history. Successes are written by the app with
/// their session; failures, paused clients and refused accounts by the reviewed sign-in function.
/// Append-only: the application role may insert and read, never change or delete.
/// </summary>
public sealed class SignInAttempt : ITenantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>succeeded, failed, throttled, inactive or expired (<see cref="SignInOutcomes"/>).</summary>
    public string Outcome { get; set; } = "";

    /// <summary>The client key failures are counted under: the IPv4 address or the IPv6 /64.</summary>
    public string Source { get; set; } = "";
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public Guid? SessionId { get; set; }

    /// <summary>How the attempt signed in or tried to (<see cref="SignInMethods"/>): every attempt
    /// the reviewed sign-in function records is a password (or set-up code) attempt, the column's
    /// default; a passkey sign-in is recorded by the app. Null on attempts recorded before the
    /// method was (round 9): passkeys existed from round 8, so those cannot be told apart.</summary>
    public string? Method { get; set; }
}

public static class SignInMethods
{
    /// <summary>A password, a temporary password or a one-time set-up code.</summary>
    public const string Password = "password";

    /// <summary>A passkey: the device's signature, after the person confirmed on it.</summary>
    public const string Passkey = "passkey";
}

public static class SignInOutcomes
{
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string Throttled = "throttled";
    public const string Inactive = "inactive";
    public const string Expired = "expired";
}

public sealed class Role : TenantEntity
{
    public string NameEn { get; set; } = "";
    public string NameAr { get; set; } = "";

    /// <summary>Permission keys the role grants.</summary>
    public List<string> Permissions { get; set; } = [];

    /// <summary>System roles (Administrator) are maintained by the platform and cannot be
    /// edited or deleted.</summary>
    public bool IsSystem { get; set; }

    /// <summary>Stable key for system roles (administrator), null for tenant-defined roles.</summary>
    public string? SystemKey { get; set; }
}

public sealed class UserRole : TenantEntity
{
    public Guid UserId { get; set; }
    public Guid RoleId { get; set; }
}

/// <summary>
/// A role a user holds in one company only: what it grants counts while the user works in that
/// company and nowhere else ("accountant in the Dubai LLC, read-only in the JAFZA entity"). Rows
/// belong to their company (row-level security shows a caller only the companies they work in;
/// the user's own rows stay readable to their session, which reads them before its scope exists).
/// A role in <see cref="UserRole"/> applies in every company.
/// </summary>
public sealed class UserCompanyRole : TenantEntity, ICompanyOwned
{
    public Guid UserId { get; set; }
    public Guid RoleId { get; set; }
    public Guid CompanyId { get; set; }
}

/// <summary>A signed-in session. Only the SHA-256 hash of the token is stored.</summary>
public sealed class Session : TenantEntity
{
    public Guid UserId { get; set; }
    public byte[] TokenHash { get; set; } = [];
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
}

/// <summary>
/// A passkey (a WebAuthn public-key credential) a user registered to sign in without a password.
/// The private key never leaves the person's device or password manager; the server keeps only
/// the public key and checks the device's signature over a fresh challenge. Not secret, but the
/// usage columns change at every sign-in and stay out of the audit trail (the sign-in itself is
/// recorded with its session).
/// </summary>
public sealed class Passkey : TenantEntity
{
    public Guid UserId { get; set; }

    /// <summary>The credential id the authenticator chose (16 to 1023 bytes).</summary>
    public byte[] CredentialId { get; set; } = [];

    /// <summary>The public key, as a DER SubjectPublicKeyInfo.</summary>
    public byte[] PublicKey { get; set; } = [];

    /// <summary>COSE algorithm: -7 (ES256) or -257 (RS256).</summary>
    public int Algorithm { get; set; }

    /// <summary>The person's own label ("Work laptop").</summary>
    public string Name { get; set; } = "";

    /// <summary>The authenticator's signature counter (0 for passkeys synced by a password manager).</summary>
    public long SignCount { get; set; }

    /// <summary>The credential can be backed up (a synced passkey) and, last seen, is.</summary>
    public bool BackupEligible { get; set; }
    public bool BackedUp { get; set; }

    /// <summary>How the browser said it can reach the authenticator (internal, hybrid, usb, nfc, ble).</summary>
    public List<string> Transports { get; set; } = [];
    public DateTimeOffset? LastUsedAt { get; set; }

    /// <summary>When the challenge of the last accepted sign-in was issued: a signed answer to an
    /// older or the same challenge is a replay and is refused.</summary>
    public DateTimeOffset? LastChallengeAt { get; set; }
}

public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options, ITenantContext? tenant = null)
    : ModuleDbContext(options, tenant)
{
    public const string SchemaName = "identity";

    protected override string Schema => SchemaName;

    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<UserCompanyRole> UserCompanyRoles => Set<UserCompanyRole>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<UserCredential> Credentials => Set<UserCredential>();
    public DbSet<SignInAttempt> SignInAttempts => Set<SignInAttempt>();
    public DbSet<Passkey> Passkeys => Set<Passkey>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.ToTable("users", t =>
            {
                t.HasCheckConstraint("ck_users_language", "language IN ('en', 'ar')");
                t.HasCheckConstraint("ck_users_numerals", "numerals IN ('latn', 'arab')");
                t.HasCheckConstraint("ck_users_theme", "theme IS NULL OR theme IN ('system', 'light', 'dark', 'hc')");
                t.HasCheckConstraint("ck_users_density", "density IS NULL OR density IN ('compact', 'comfortable')");
                t.HasCheckConstraint("ck_users_email_normalized", "email_normalized = lower(btrim(email))");
                t.HasCheckConstraint("ck_users_company_role_count", "company_role_count >= 0");
                t.HasCheckConstraint("ck_users_device_approval",
                    "(device_approval_hash IS NULL AND device_approval_until IS NULL) OR (length(device_approval_hash) = 32 AND device_approval_until IS NOT NULL)");
            });
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.EmailNormalized).HasMaxLength(254);
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.DisplayNameAr).HasMaxLength(200);
            e.Property(x => x.Language).HasMaxLength(2);
            // Bulk seeding copies rows without this column; the database fills the default.
            e.Property(x => x.Numerals).HasMaxLength(4).HasDefaultValue("latn");
            e.Property(x => x.Theme).HasMaxLength(8);
            e.Property(x => x.Density).HasMaxLength(12);
            e.HasIndex(x => new { x.TenantId, x.EmailNormalized }).IsUnique();
            // Sign-in looks a user up by e-mail before the tenant is known.
            e.HasIndex(x => x.EmailNormalized);
            e.HasIndex(x => new { x.TenantId, x.DisplayName });
            // List framework: word search on trigram indexes, keyset order on (tenant, column, id).
            e.HasIndex(x => new { x.DisplayName, x.EmailNormalized }, "ix_users_search")
                .HasMethod("gin").HasOperators("gin_trgm_ops", "gin_trgm_ops");
            e.HasIndex(x => x.DisplayNameAr, "ix_users_search_ar").HasMethod("gin").HasOperators("gin_trgm_ops");
            e.HasIndex(x => new { x.TenantId, x.CreatedAt, x.Id });
            e.HasIndex(x => new { x.TenantId, x.LastSignInAt, x.Id });
            // Kept by the count_company_roles trigger, never written by the application.
            e.Property(x => x.CompanyRoleCount).HasDefaultValue(0).ValueGeneratedOnAddOrUpdate();
        });

        modelBuilder.Entity<Role>(e =>
        {
            e.ToTable("roles", t => t.HasCheckConstraint("ck_roles_system_key", "(is_system AND system_key IS NOT NULL) OR (NOT is_system AND system_key IS NULL)"));
            e.Property(x => x.NameEn).HasMaxLength(100);
            e.Property(x => x.NameAr).HasMaxLength(100);
            e.Property(x => x.SystemKey).HasMaxLength(40);
            e.Property(x => x.Permissions).HasColumnType("text[]");
            e.HasIndex(x => new { x.TenantId, x.NameEn }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.SystemKey }).IsUnique();
        });

        modelBuilder.Entity<UserRole>(e =>
        {
            e.ToTable("user_roles");
            e.HasIndex(x => new { x.TenantId, x.UserId, x.RoleId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.RoleId });
            e.HasOne<User>().WithMany().HasForeignKey(x => new { x.TenantId, x.UserId })
                .HasPrincipalKey(u => new { u.TenantId, u.Id }).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Role>().WithMany().HasForeignKey(x => new { x.TenantId, x.RoleId })
                .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserCompanyRole>(e =>
        {
            e.ToTable("user_company_roles");
            e.HasIndex(x => new { x.TenantId, x.UserId, x.RoleId, x.CompanyId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.RoleId });
            e.HasIndex(x => new { x.TenantId, x.CompanyId });
            e.HasOne<User>().WithMany().HasForeignKey(x => new { x.TenantId, x.UserId })
                .HasPrincipalKey(u => new { u.TenantId, u.Id }).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Role>().WithMany().HasForeignKey(x => new { x.TenantId, x.RoleId })
                .HasPrincipalKey(r => new { r.TenantId, r.Id }).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserCredential>(e =>
        {
            e.ToTable("user_credentials", t =>
                t.HasCheckConstraint("ck_user_credentials_expiry", "expires_at IS NULL OR must_change"));
            e.HasKey(x => x.Id);
            e.Property(x => x.PasswordHash).HasMaxLength(200);
            e.HasOne<User>().WithOne().HasForeignKey<UserCredential>(x => new { x.TenantId, x.Id })
                .HasPrincipalKey<User>(u => new { u.TenantId, u.Id }).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SignInAttempt>(e =>
        {
            e.ToTable("sign_in_attempts", t =>
            {
                t.HasCheckConstraint("ck_sign_in_attempts_outcome", "outcome IN ('succeeded', 'failed', 'throttled', 'inactive', 'expired')");
                t.HasCheckConstraint("ck_sign_in_attempts_method", "method IN ('password', 'passkey')");
            });
            e.HasKey(x => x.Id);
            // The reviewed sign-in function records password attempts without naming the method.
            e.Property(x => x.Method).HasMaxLength(20).HasDefaultValueSql("'password'");
            e.Property(x => x.Outcome).HasMaxLength(20);
            e.Property(x => x.Source).HasMaxLength(64);
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.Property(x => x.UserAgent).HasMaxLength(400);
            e.HasIndex(x => new { x.TenantId, x.UserId, x.OccurredAt });
            // The sign-in function counts a client's recent failures on one account.
            e.HasIndex(x => new { x.UserId, x.Source, x.OccurredAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => new { x.TenantId, x.UserId })
                .HasPrincipalKey(u => new { u.TenantId, u.Id }).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Passkey>(e =>
        {
            e.ToTable("passkeys", t =>
            {
                t.HasCheckConstraint("ck_passkeys_algorithm", "algorithm IN (-7, -257)");
                t.HasCheckConstraint("ck_passkeys_credential_id", "octet_length(credential_id) BETWEEN 16 AND 1023");
                t.HasCheckConstraint("ck_passkeys_sign_count", "sign_count >= 0");
            });
            e.Property(x => x.CredentialId).HasColumnType("bytea");
            e.Property(x => x.PublicKey).HasColumnType("bytea");
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Transports).HasColumnType("text[]");
            // A credential id is unique within the workspace (never across workspaces: a
            // platform-wide unique index would tell one workspace what another holds).
            e.HasIndex(x => new { x.TenantId, x.CredentialId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.UserId, x.CreatedAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => new { x.TenantId, x.UserId })
                .HasPrincipalKey(u => new { u.TenantId, u.Id }).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Session>(e =>
        {
            e.ToTable("sessions");
            e.Property(x => x.TokenHash).HasColumnType("bytea");
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.Property(x => x.UserAgent).HasMaxLength(400);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.UserId, x.CreatedAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => new { x.TenantId, x.UserId })
                .HasPrincipalKey(u => new { u.TenantId, u.Id }).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

internal sealed class IdentityDbContextDesignFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    public IdentityDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>();
        DataRegistration.ConfigureNpgsql(options, "Host=localhost;Database=design", IdentityDbContext.SchemaName);
        return new IdentityDbContext(options.Options);
    }
}

internal sealed class UserDirectory(IdentityDbContext db, ModuleCatalog catalog, ModuleSwitchState switches) : IUserDirectory
{
    public async Task<IReadOnlyDictionary<Guid, UserSummary>> GetAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<Guid, UserSummary>();
        }
        return await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new UserSummary(u.Id, u.DisplayName, u.Email, u.DisplayNameAr, u.Language))
            .ToDictionaryAsync(u => u.Id, cancellationToken);
    }

    public async Task<UserSummaryPage> SearchAsync(string? search, int skip, int take, CancellationToken cancellationToken, string? language = null)
    {
        var query = db.Users.AsNoTracking();
        var arabic = string.Equals(language, "ar", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(search))
        {
            var all = arabic ? query.OrderBy(u => u.DisplayNameAr ?? u.DisplayName) : query.OrderBy(u => u.DisplayName);
            return await PageAsync(all.ThenBy(u => u.Id), await query.CountAsync(cancellationToken), skip, take, cancellationToken);
        }
        var text = search.Trim().ToLowerInvariant();
        var pattern = "%" + ListBinding<User>.EscapeLike(text) + "%";
        var startsWith = ListBinding<User>.EscapeLike(text) + "%";
        var equalTo = ListBinding<User>.EscapeLike(text);
        var contains = NameMatch.Pattern(text, NameMatch.Position.Anywhere);
        var starts = NameMatch.Pattern(text, NameMatch.Position.Start);
        var exact = NameMatch.Pattern(text, NameMatch.Position.Whole);
        query = query.Where(u => EF.Functions.ILike(u.EmailNormalized, pattern, "\\") || EF.Functions.ILike(u.DisplayName, pattern, "\\")
            || (u.DisplayNameAr != null && Regex.IsMatch(u.DisplayNameAr, contains)));
        var total = await query.CountAsync(cancellationToken);
        var ranked = query.OrderBy(u => EF.Functions.ILike(u.DisplayName, equalTo, "\\") || EF.Functions.ILike(u.EmailNormalized, equalTo, "\\")
                || (u.DisplayNameAr != null && Regex.IsMatch(u.DisplayNameAr, exact)) ? 0
            : EF.Functions.ILike(u.DisplayName, startsWith, "\\") || EF.Functions.ILike(u.EmailNormalized, startsWith, "\\")
                || (u.DisplayNameAr != null && Regex.IsMatch(u.DisplayNameAr, starts)) ? 1 : 2);
        ranked = arabic ? ranked.ThenBy(u => u.DisplayNameAr ?? u.DisplayName) : ranked.ThenBy(u => u.DisplayName);
        return await PageAsync(ranked.ThenBy(u => u.Id), total, skip, take, cancellationToken);
    }

    private static async Task<UserSummaryPage> PageAsync(IOrderedQueryable<User> ordered, int total, int skip, int take, CancellationToken cancellationToken)
    {
        var items = await ordered.Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, UserEndpoints.MaxPageSize))
            .Select(u => new UserSummary(u.Id, u.DisplayName, u.Email, u.DisplayNameAr, u.Language))
            .ToListAsync(cancellationToken);
        return new UserSummaryPage(items, total);
    }

    public async Task<ListResult<UserSummary>> QueryListAsync(string listKey, ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        // Only lists bound to identity's users resolve here (ListBinding<User> throws otherwise).
        var result = await catalog.ListBinding<User>(listKey).QueryAsync(db.Users.AsNoTracking(), request, http, cancellationToken);
        return result.Map(u => new UserSummary(u.Id, u.DisplayName, u.Email, u.DisplayNameAr, u.Language));
    }

    public async Task<IReadOnlySet<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var grants = await GrantQueries.ForUserAsync(db, userId, catalog, ownRows: false, cancellationToken);
        // Roles held in companies outside the current scope grant what nobody here can see: the
        // user counts as holding everything, so only someone who holds everything acts on them.
        var held = grants.Hidden > 0 ? catalog.PermissionKeys.ToHashSet(StringComparer.Ordinal) : grants.Anywhere();
        // A module the workspace has off grants nothing, to the caller (whose session leaves it out) or to this user (p17).
        return (await switches.AvailableAsync(held, cancellationToken)).ToHashSet(StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<UserSummary>> GetUsersInRoleAsync(Guid roleId, CancellationToken cancellationToken) =>
        await db.UserRoles.AsNoTracking().Where(r => r.RoleId == roleId)
            .Join(db.Users.AsNoTracking().Where(u => u.IsActive), r => r.UserId, u => u.Id, (r, u) => u)
            .OrderBy(u => u.DisplayName).ThenBy(u => u.Id)
            .Select(u => new UserSummary(u.Id, u.DisplayName, u.Email, u.DisplayNameAr, u.Language))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, RoleSummary>> GetRolesAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken) =>
        roleIds.Count == 0 ? new Dictionary<Guid, RoleSummary>()
            : await db.Roles.AsNoTracking().Where(r => roleIds.Contains(r.Id)).Select(r => new RoleSummary(r.Id, r.NameEn, r.NameAr)).ToDictionaryAsync(r => r.Id, cancellationToken);

    public async Task<IReadOnlyList<RoleSummary>> SearchRolesAsync(string? search, int take, CancellationToken cancellationToken)
    {
        var query = db.Roles.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = "%" + ListBinding<User>.EscapeLike(search.Trim().ToLowerInvariant()) + "%";
            query = query.Where(r => EF.Functions.ILike(r.NameEn, pattern, "\\") || EF.Functions.ILike(r.NameAr, pattern, "\\"));
        }
        return await query.OrderBy(r => r.NameEn).ThenBy(r => r.Id).Take(Math.Clamp(take, 1, 50))
            .Select(r => new RoleSummary(r.Id, r.NameEn, r.NameAr)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> GetRoleIdsAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.UserRoles.AsNoTracking().Where(r => r.UserId == userId).Select(r => r.RoleId).ToListAsync(cancellationToken);

    public async Task<UserSummary?> FindByEmailAsync(string email, CancellationToken cancellationToken)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return await db.Users.AsNoTracking().Where(u => u.EmailNormalized == normalized)
            .Select(u => new UserSummary(u.Id, u.DisplayName, u.Email, u.DisplayNameAr, u.Language))
            .SingleOrDefaultAsync(cancellationToken);
    }
}

public sealed class AuthOptions
{
    /// <summary>Absolute session lifetime.</summary>
    public int SessionHours { get; set; } = 12;

    /// <summary>Failed attempts from one client on one account, within
    /// <see cref="LockoutMinutes"/>, after which that client (only) is paused on that account.
    /// The sign-in function clamps it to 3–50.</summary>
    public int LockoutThreshold { get; set; } = 5;

    /// <summary>The window failures are counted in, in minutes (clamped to 1–1440).</summary>
    public int LockoutMinutes { get; set; } = 15;

    /// <summary>How long a set-up code (invitation or reset) works, in hours.</summary>
    public int SetupCodeHours { get; set; } = 168;

    /// <summary>Always mark the cookie Secure (set in production behind TLS). When false the
    /// cookie is Secure only on HTTPS requests, so the local demo works over http://localhost.</summary>
    public bool AlwaysSecureCookie { get; set; }

    /// <summary>Key that signs the trusted-device cookie (<see cref="TrustedDevices"/>). Set it
    /// when several app instances serve one deployment, so each accepts the others' cookies;
    /// unset, each process signs with a random key of its own and devices fall back to their
    /// network address after a restart.</summary>
    public string? DeviceKey { get; set; }

    /// <summary>How long a browser stays a trusted device of an account after signing in to it.</summary>
    public int DeviceDays { get; set; } = 180;

    /// <summary>Addresses many clients share (comma-separated addresses or CIDR networks, such as
    /// an office's NAT address when the deployment sees real client addresses), shown so in the
    /// sign-in history; from them a valid set-up code still signs in while sign-in there is paused
    /// (<see cref="ClientAddresses"/>).</summary>
    public string? SharedAddresses { get; set; }

    /// <summary>Treat the gateways in this server's routing table as shared (on by default: in a
    /// container every client reaching a published port arrives from the network's gateway).</summary>
    public bool DetectGateways { get; set; } = true;

    /// <summary>How long a device the user or an administrator let sign in may use that, in
    /// minutes (clamped to 5–1440): its first sign-in must come within it.</summary>
    public int DeviceApprovalMinutes { get; set; } = 60;

    /// <summary>The WebAuthn relying party id passkeys are made for: the site's host name (or a
    /// parent domain of it). Unset: the host name each request arrives at. Set it when the app is
    /// served under more than one host name, so a passkey made on one works on the others.</summary>
    public string? PasskeyRpId { get; set; }

    /// <summary>The page origins (scheme, host and port) passkey answers may come from. Unset: the
    /// origin of the request itself.</summary>
    public List<string> PasskeyOrigins { get; set; } = [];

    /// <summary>How long a passkey challenge stays valid, in seconds.</summary>
    public int PasskeyChallengeSeconds { get; set; } = 300;

    /// <summary>Adding a passkey needs a session signed in within this many minutes: someone who
    /// finds a browser left signed in cannot add a way back into the account without the password.</summary>
    public int PasskeyRecentSignInMinutes { get; set; } = 10;

    /// <summary>Passkeys one user may hold.</summary>
    public int PasskeysPerUser { get; set; } = 20;
}

/// <summary>The kinds of notification identity sends (registered in <see cref="IdentityModule"/>).</summary>
internal static class IdentityNotifications
{
    public const string Invitation = "identity.invitation";
    public const string PasswordReset = "identity.passwordReset";
}

/// <summary>What the workspace uses of the plan's limit of active users (p17).</summary>
internal sealed class ActiveUsersUsage(IdentityDbContext db) : Erp.Modules.Platform.Contracts.IPlanUsage
{
    public string Limit => Erp.Modules.Platform.Contracts.PlanLimit.Users;

    public async Task<long> UsedAsync(CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking().CountAsync(u => u.IsActive, cancellationToken);
}
