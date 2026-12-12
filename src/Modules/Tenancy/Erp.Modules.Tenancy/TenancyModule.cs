using Erp.Kernel.Audit;
using Erp.Kernel.Data;
using Erp.Kernel.Lists;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Kernel.Shell;
using Erp.Modules.Identity.Contracts;
using Erp.Modules.Tenancy.Access;
using Erp.Modules.Tenancy.Branches;
using Erp.Modules.Tenancy.Companies;
using Erp.Modules.Tenancy.Contracts;
using Erp.Modules.Tenancy.Provisioning;
using Erp.Modules.Tenancy.Seeding;
using Erp.Modules.Tenancy.Workplace;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.Modules.Tenancy;

/// <summary>
/// Tenants (customer workspaces) and their settings, companies and branches within a tenant, which
/// companies and branches each user may work in, and the user's working company and branch. A
/// user's companies become the company scope of every request (row-level security on every table
/// that carries <c>company_id</c>, see <see cref="CompanyScopeBinder"/>).
/// </summary>
public sealed class TenancyModule : ErpModule
{
    public override string Name => "tenancy";

    public override void Register(ModuleBuilder module)
    {
        module.Permissions([.. TenancyPermissions.All]);
        module.DbContext<TenancyDbContext>();
        module.Services.AddScoped<TenantDirectory>();
        module.Services.AddScoped<ITenantDirectory>(sp => sp.GetRequiredService<TenantDirectory>());
        module.Services.AddScoped<ITenantLifecycle, TenantLifecycle>();
        module.Services.AddSingleton<IOperatorTenantDirectory, Provisioning.OperatorTenantDirectory>();
        module.Services.AddScoped<Provisioning.WorkspaceProvisioning>();
        module.Services.AddScoped<IWorkspaceProvisioning>(sp => sp.GetRequiredService<Provisioning.WorkspaceProvisioning>());
        module.Services.AddScoped<ISessionPrefetch>(sp => sp.GetRequiredService<TenantDirectory>());
        module.Services.AddScoped<ICompanyDirectory, CompanyDirectory>();
        module.Services.AddScoped<IBranchDirectory, BranchDirectory>();
        module.Services.AddScoped<IUserWorkplaces, Workplace.UserWorkplaces>();
        module.Services.AddScoped<CompanyScopeBinder>();
        module.Services.AddScoped<ISessionScopeBinder>(sp => sp.GetRequiredService<CompanyScopeBinder>());
        module.Services.AddScoped<ISessionPrefetch>(sp => sp.GetRequiredService<CompanyScopeBinder>());
        module.Services.AddScoped<TenancyBranchScope>();
        module.Endpoints(group =>
        {
            TenancyEndpoints.Map(group);
            CompanyEndpoints.Map(group);
            BranchEndpoints.Map(group);
            AccessEndpoints.Map(group);
            WorkplaceEndpoints.Map(group);
        });
        module.Menu(new MenuEntry("tenancy.companies", "tenancy.menu.companies", "/tenancy/companies", TenancyPermissions.CompaniesRead, Order: 830, Group: "settings"));
        module.Menu(new MenuEntry("tenancy.branches", "tenancy.menu.branches", "/tenancy/branches", TenancyPermissions.BranchesRead, Order: 840, Group: "settings"));
        module.Menu(new MenuEntry("tenancy.access", "tenancy.menu.access", "/tenancy/access", TenancyPermissions.AccessRead, Order: 820, Group: "settings"));
        module.Menu(new MenuEntry("tenancy.tenant", "tenancy.menu.tenant", "/tenancy/tenant", TenancyPermissions.TenantRead, Order: 900, Group: "settings"));
        module.List(CompaniesList.Create());
        module.List(BranchesList.Create());
        // The audit trail shows these records' history to whoever may read them.
        module.AuditedRecord(new AuditRecordType("tenancy.tenants", "tenancy.record.tenant", TenancyPermissions.TenantRead));
        module.AuditedRecord(new AuditRecordType("tenancy.companies", "tenancy.record.company", TenancyPermissions.CompaniesRead, "/tenancy/companies/{id}"));
        module.AuditedRecord(new AuditRecordType("tenancy.branches", "tenancy.record.branch", TenancyPermissions.BranchesRead, "/tenancy/branches/{id}", RecordIsBranch: true));
        // The access form shows a user's company access by the user's id.
        module.AuditedRecord(new AuditRecordType("tenancy.user_company_access", "tenancy.record.companyAccess", TenancyPermissions.AccessRead, OwnerField: "user_id"));
        module.AuditedRecord(new AuditRecordType("tenancy.user_branch_access", "tenancy.record.branchAccess", TenancyPermissions.AccessRead));
        module.AuditedRecord(new AuditRecordType("tenancy.user_workplaces", "tenancy.record.workplace", TenancyPermissions.AccessRead));
        module.AuditedRecord(new AuditRecordType("tenancy.user_company_totals", "tenancy.record.companyTotals", TenancyPermissions.AccessRead));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<TenancyDbContext, Company>("tenancy.companies", "tenancy.export.companies"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<TenancyDbContext, Branch>("tenancy.branches", "tenancy.export.branches"));
        // Files can be attached to these records (p11): read with the record's read permission, added and deleted with its update permission.
        module.AttachmentRecord(Erp.Kernel.Attachments.AttachmentEntities.For<TenancyDbContext, Company, string>("tenancy.companies", "tenancy.menu.companies", TenancyPermissions.CompaniesRead, TenancyPermissions.CompaniesUpdate, "/api/tenancy/companies", e => e.LegalNameEn, e => e.Id));
        module.AttachmentRecord(Erp.Kernel.Attachments.AttachmentEntities.For<TenancyDbContext, Branch, string>("tenancy.branches", "tenancy.menu.branches", TenancyPermissions.BranchesRead, TenancyPermissions.BranchesUpdate, "/api/tenancy/branches", e => e.NameEn, e => e.CompanyId,
            // Someone limited to some branches of the company changes only those branches (the branches' own write rule; critic p11 round 4).
            writeRule: (services, branch, _) => Task.FromResult(services.GetRequiredService<TenancyBranchScope>().Allows(branch.CompanyId, branch.Id)
                ? null : Erp.Kernel.Data.CrossBranchWriteException.DefaultCode)));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<TenancyDbContext, UserCompanyAccess>("tenancy.user_company_access", "tenancy.export.companyAccess"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<TenancyDbContext, UserBranchAccess>("tenancy.user_branch_access", "tenancy.export.branchAccess"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<TenancyDbContext, Tenant>("tenancy.tenants", "tenancy.export.tenant"));
        module.ExportRecord(Erp.Kernel.ImportExport.ExportEntities.For<TenancyDbContext, UserWorkplace>("tenancy.user_workplaces", "tenancy.export.workplaces"));
        module.ExportOmitted("tenancy.user_company_totals", Erp.Kernel.ImportExport.ExportOmissionKinds.Derived, "A count of each user's company access rows, kept by a trigger from tenancy.user_company_access, which is exported.");
        // The access list's rows are identity's users: identity's users list serves its query.
        module.List(AccessList.Definition, servedBy: IdentityLists.Users);
        // Reports print the three lists exactly as their screens show them.
        module.ListRows(CompaniesList.Key, async (services, request, http, cancellationToken) =>
            (await CompanyEndpoints.PageAsync(services.GetRequiredService<TenancyDbContext>(), services.GetRequiredService<ModuleCatalog>(), request, http, cancellationToken)).Map(r => (object)r));
        module.ListRows(BranchesList.Key, async (services, request, http, cancellationToken) =>
            (await BranchEndpoints.PageAsync(services.GetRequiredService<TenancyDbContext>(), services.GetRequiredService<ModuleCatalog>(), request, http, cancellationToken)).Map(r => (object)r));
        module.ListRows(AccessList.Key, async (services, request, http, cancellationToken) =>
            (await AccessEndpoints.PageAsync(services.GetRequiredService<TenancyDbContext>(), services.GetRequiredService<IUserDirectory>(), request, http, cancellationToken)).Map(r => (object)r));
        module.Report<Reports.CompanyProfileReport>(Reports.CompanyProfileReport.Definition);
        module.Report<Reports.BranchDirectoryReport>(Reports.BranchDirectoryReport.Definition);
        module.Seeder<TenancySeeder>();
        module.Seeder<TenancyAccessSeeder>();
        module.IsolationProbe<CompanyLogoProbe>();
        module.Command(TenantCommand.Definition);
    }
}

/// <summary>A customer workspace. Its <c>tenant_id</c> always equals its own id (check
/// constraint), so the same row-level security policy that guards every other table guards this
/// one. Every company of the workspace shares it (<see cref="IWorkspaceWide"/>): someone limited to
/// some companies, or some branches of one, reads it but never changes it.</summary>
public sealed class Tenant : TenantEntity, IWorkspaceWide
{
    public string Code { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NameAr { get; set; } = "";
    public string Status { get; set; } = TenantStatus.Active;

    /// <summary>Language new users and printed documents start in (en or ar).</summary>
    public string DefaultLanguage { get; set; } = "en";

    /// <summary>IANA time zone the workspace's dates are shown in.</summary>
    public string TimeZone { get; set; } = TenantSettings.DefaultTimeZone;

    /// <summary>First day of the working week (monday, sunday or saturday).</summary>
    public string WeekStart { get; set; } = "monday";

    /// <summary>How many companies the workspace has, kept by the database (a trigger on company
    /// inserts; companies are never deleted). Never shown: it tells whether a caller works in
    /// every company (see <see cref="CompanyAccessRules"/>) without reading companies outside the
    /// caller's scope.</summary>
    public int CompanyCount { get; set; }
}

public static class TenantStatus
{
    public const string Active = "active";
    public const string Suspended = "suspended";
}

/// <summary>
/// A legal entity within a tenant: its own trade licence, tax registration, base currency and
/// fiscal year. Its <c>company_id</c> always equals its own id, so the company-scope policy that
/// guards company data guards the company record itself. Every branch of the company shares it
/// (<see cref="ICompanyWide"/>): someone limited to some branches reads it but never changes it.
/// </summary>
public sealed class Company : TenantEntity, ICompanyWide
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    /// <summary>Legal name in English; never empty or blank (the API and the database both refuse it).</summary>
    public string LegalNameEn { get; set; } = "";

    /// <summary>Legal name in Arabic; empty when only the English name is known (Arabic documents
    /// then print the English one), unless <see cref="ArabicLegalNameRequired"/>.</summary>
    public string LegalNameAr { get; set; } = "";

    /// <summary>The company's own setting (off by default): while on, the company is never saved
    /// without an Arabic legal name (docs/compliance/arabic-legal-name-on-documents.md).</summary>
    public bool ArabicLegalNameRequired { get; set; }
    public string? TradeLicenceNumber { get; set; }
    public string? TradeLicenceAuthority { get; set; }

    /// <summary>The Tax Registration Number: exactly 15 digits, stored without spaces or dashes
    /// (docs/compliance/vat-trn-format.md).</summary>
    public string? TaxRegistrationNumber { get; set; }

    /// <summary>A tax registration number stored before the 15-digit rule that does not meet it,
    /// kept as it was so nobody loses it, until the company is saved with a valid one.</summary>
    public string? LegacyTaxRegistrationNumber { get; set; }

    /// <summary>ISO 4217 code of the currency the company keeps its books in.</summary>
    public string BaseCurrency { get; set; } = "AED";
    public int FiscalYearStartMonth { get; set; } = 1;
    public int FiscalYearStartDay { get; set; } = 1;
    public string? AddressLine1 { get; set; }
    public string? AddressLine2 { get; set; }
    public string? City { get; set; }
    public string? Emirate { get; set; }
    public string? PoBox { get; set; }

    /// <summary>ISO 3166-1 alpha-2.</summary>
    public string Country { get; set; } = "AE";

    /// <summary>The address in Arabic, as printed on Arabic documents.</summary>
    public string? AddressAr { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Website { get; set; }
    public byte[]? Logo { get; set; }
    public string? LogoContentType { get; set; }

    /// <summary>SHA-256 of the logo (hex): the audit trail records logo changes by hash.</summary>
    public string? LogoHash { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A place a company works from (office, warehouse, shop, factory).</summary>
public sealed class Branch : TenantEntity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NameAr { get; set; } = "";
    public string? AddressLine1 { get; set; }
    public string? AddressLine2 { get; set; }
    public string? City { get; set; }
    public string? Emirate { get; set; }
    public string? PoBox { get; set; }
    public string Country { get; set; } = "AE";
    public string? AddressAr { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A user may work in a company: in all its branches, or only those listed in
/// <see cref="UserBranchAccess"/>.</summary>
public sealed class UserCompanyAccess : TenantEntity, ICompanyOwned
{
    public Guid UserId { get; set; }
    public Guid CompanyId { get; set; }
    public bool AllBranches { get; set; } = true;
}

/// <summary>One branch a user may work in, when their company access is limited to branches.</summary>
public sealed class UserBranchAccess : TenantEntity, ICompanyOwned
{
    public Guid UserId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
}

/// <summary>How many companies a user may work in, kept by the database (a trigger on
/// <see cref="UserCompanyAccess"/> inserts and deletes). It is not scoped to companies, so a caller
/// can tell whether a user holds access outside the caller's own companies without seeing which.</summary>
public sealed class UserCompanyTotal : TenantEntity
{
    public Guid UserId { get; set; }
    public int CompanyCount { get; set; }
}

/// <summary>The company and branch a user is working in now (one row per user).</summary>
public sealed class UserWorkplace : TenantEntity, ICompanyOwned
{
    public Guid UserId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? BranchId { get; set; }

    /// <summary>The companies the user switched between most recently, newest first, at most
    /// <see cref="RecentLimit"/> (ids only). The top bar's one-click buttons follow them on every
    /// device; an id the user lost access to is dropped when read, never shown.</summary>
    public List<Guid> RecentCompanyIds { get; set; } = [];

    public const int RecentLimit = 6;
}

public sealed class TenancyDbContext : ModuleDbContext
{
    private readonly TenancyBranchScope? branches;

    /// <summary>For migrations and design-time tools (no request, so no branch limits).</summary>
    public TenancyDbContext(DbContextOptions<TenancyDbContext> options, ITenantContext? tenant = null)
        : base(options, tenant)
    {
    }

    /// <summary>For a request: the branch limits the company scope binder set apply.</summary>
    [ActivatorUtilitiesConstructor]
    public TenancyDbContext(DbContextOptions<TenancyDbContext> options, ITenantContext? tenant, TenancyBranchScope branches)
        : base(options, tenant)
    {
        this.branches = branches;
    }

    public const string SchemaName = "tenancy";

    /// <summary>Name of the branch filter: a user limited to some branches of a company sees only
    /// those branches of it (every branch of the companies where they hold every branch).</summary>
    public const string BranchFilterName = "branch";

    /// <summary>True when no company of the scope is limited to branches.</summary>
    public bool BranchFilterOff => branches is null || branches.LimitedCompanyIds.Count == 0;

    /// <summary>Companies where the user may work only in some branches.</summary>
    public Guid[] BranchLimitedCompanyIds => branches?.LimitedCompanyIds.ToArray() ?? [];

    /// <summary>The branches the user may work in, in those companies.</summary>
    public Guid[] BranchAllowedIds => branches?.AllowedBranchIds.ToArray() ?? [];

    protected override string Schema => SchemaName;

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardBranchLimits();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        GuardBranchLimits();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// The second layer behind the branch endpoints' own checks (the first answers with the reason
    /// before anything is written): in a company where the user may work in only some branches, a
    /// branch is never added or deleted, a branch code never changes (codes are unique within the
    /// company, chosen only by someone who sees every branch), and a branch the user may not work
    /// in is never written. The company record itself is guarded by the kernel (<see cref="ICompanyWide"/>).
    /// </summary>
    private void GuardBranchLimits()
    {
        if (BranchFilterOff)
        {
            return;
        }
        foreach (var entry in ChangeTracker.Entries<Branch>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }
            var company = entry.State == EntityState.Added ? entry.Entity.CompanyId : entry.Property(b => b.CompanyId).OriginalValue;
            if (!branches!.LimitedCompanyIds.Contains(company) && !branches.LimitedCompanyIds.Contains(entry.Entity.CompanyId))
            {
                continue;
            }
            if (entry.State != EntityState.Added && !branches.AllowedBranchIds.Contains(entry.Entity.Id))
            {
                // Not a branch of theirs: as if it were not there.
                throw new CrossCompanyWriteException(nameof(Branch));
            }
            if (entry.State is EntityState.Added or EntityState.Deleted ||
                entry.Property(b => b.Code).OriginalValue != entry.Entity.Code ||
                entry.Property(b => b.CompanyId).OriginalValue != entry.Entity.CompanyId)
            {
                throw new CrossBranchWriteException(nameof(Branch), "tenancy.branchNeedsEveryBranch");
            }
        }
    }

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<UserCompanyAccess> CompanyAccess => Set<UserCompanyAccess>();
    public DbSet<UserBranchAccess> BranchAccess => Set<UserBranchAccess>();
    public DbSet<UserWorkplace> Workplaces => Set<UserWorkplace>();
    public DbSet<UserCompanyTotal> CompanyTotals => Set<UserCompanyTotal>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Tenant>(e =>
        {
            e.ToTable("tenants", t =>
            {
                t.HasCheckConstraint("ck_tenants_status", "status IN ('active', 'suspended')");
                t.HasCheckConstraint("ck_tenants_tenant_is_self", "tenant_id = id");
                t.HasCheckConstraint("ck_tenants_code", "code ~ '^[a-z0-9][a-z0-9-]{1,39}$'");
                t.HasCheckConstraint("ck_tenants_default_language", "default_language IN ('en', 'ar')");
                t.HasCheckConstraint("ck_tenants_week_start", "week_start IN ('monday', 'sunday', 'saturday')");
            });
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.NameEn).HasMaxLength(200);
            e.Property(x => x.NameAr).HasMaxLength(200);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.DefaultLanguage).HasMaxLength(2).HasDefaultValue("en").HasSentinel("");
            e.Property(x => x.TimeZone).HasMaxLength(64).HasDefaultValue(TenantSettings.DefaultTimeZone).HasSentinel("");
            e.Property(x => x.WeekStart).HasMaxLength(10).HasDefaultValue("monday").HasSentinel("");
            e.Property(x => x.CompanyCount).HasDefaultValue(0);
            e.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<Company>(e =>
        {
            e.ToTable("companies", t =>
            {
                t.HasCheckConstraint("ck_companies_company_is_self", "company_id = id");
                t.HasCheckConstraint("ck_companies_code", "code ~ '^[A-Z0-9][A-Z0-9-]{1,19}$'");
                t.HasCheckConstraint("ck_companies_base_currency", "base_currency ~ '^[A-Z]{3}$'");
                t.HasCheckConstraint("ck_companies_country", "country ~ '^[A-Z]{2}$'");
                t.HasCheckConstraint("ck_companies_fiscal_year_start", "fiscal_year_start_month BETWEEN 1 AND 12 AND fiscal_year_start_day BETWEEN 1 AND 31");
                t.HasCheckConstraint("ck_companies_logo", "(logo IS NULL) = (logo_content_type IS NULL) AND (logo IS NULL) = (logo_hash IS NULL)");
                // The English legal name is required (the API's tenancyLegalNameEn rule, p06 round 3);
                // the database holds the same line so no other writer can store an empty or blank one.
                t.HasCheckConstraint("ck_companies_legal_name", "btrim(legal_name_en) <> ''");
                // The company's own setting makes the Arabic legal name required (owner, 2026-10-10).
                t.HasCheckConstraint("ck_companies_legal_name_ar_required", "NOT arabic_legal_name_required OR btrim(legal_name_ar) <> ''");
                // A TRN is exactly 15 digits, stored without the spaces and dashes typed (owner,
                // 2026-10-10; docs/compliance/vat-trn-format.md), the API's tenancyTaxNumber rule.
                t.HasCheckConstraint("ck_companies_tax_registration_number", "tax_registration_number ~ '^[0-9]{15}$'");
            });
            ConfigureAddress(e);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.LegalNameEn).HasMaxLength(200);
            e.Property(x => x.LegalNameAr).HasMaxLength(200);
            e.Property(x => x.TradeLicenceNumber).HasMaxLength(50);
            e.Property(x => x.TradeLicenceAuthority).HasMaxLength(100);
            e.Property(x => x.TaxRegistrationNumber).HasMaxLength(15);
            e.Property(x => x.LegacyTaxRegistrationNumber).HasMaxLength(20);
            e.Property(x => x.BaseCurrency).HasMaxLength(3);
            e.Property(x => x.Website).HasMaxLength(200);
            e.Property(x => x.Logo).HasColumnType("bytea");
            e.Property(x => x.LogoContentType).HasMaxLength(20);
            e.Property(x => x.LogoHash).HasMaxLength(64);
            e.HasIndex(x => new { x.TenantId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.LegalNameEn });
            // List framework: word search on trigram indexes, keyset order on (tenant, column, id).
            e.HasIndex(x => new { x.Code, x.LegalNameEn, x.LegalNameAr }, "ix_companies_search")
                .HasMethod("gin").HasOperators("gin_trgm_ops", "gin_trgm_ops", "gin_trgm_ops");
            e.HasIndex(x => new { x.TenantId, x.LegalNameAr, x.Id });
            e.HasIndex(x => new { x.TenantId, x.City, x.Id });
            // Children reference (tenant_id, company_id): the database refuses a child in another
            // tenant's company.
            e.HasAlternateKey(x => new { x.TenantId, x.CompanyId });
        });

        modelBuilder.Entity<Branch>(e =>
        {
            e.ToTable("branches", t =>
            {
                t.HasCheckConstraint("ck_branches_code", "code ~ '^[A-Z0-9][A-Z0-9-]{1,19}$'");
                t.HasCheckConstraint("ck_branches_country", "country ~ '^[A-Z]{2}$'");
                t.HasCheckConstraint("ck_branches_name", "name_en <> '' OR name_ar <> ''");
            });
            ConfigureAddress(e);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.NameEn).HasMaxLength(200);
            e.Property(x => x.NameAr).HasMaxLength(200);
            e.HasIndex(x => new { x.TenantId, x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.NameEn });
            // List framework: word search on trigram indexes, keyset order on (tenant, column, id).
            e.HasIndex(x => new { x.Code, x.NameEn, x.NameAr }, "ix_branches_search")
                .HasMethod("gin").HasOperators("gin_trgm_ops", "gin_trgm_ops", "gin_trgm_ops");
            e.HasIndex(x => new { x.TenantId, x.Code, x.Id });
            e.HasIndex(x => new { x.TenantId, x.NameAr, x.Id });
            e.HasIndex(x => new { x.TenantId, x.City, x.Id });
            // (tenant, company, branch): a branch reference also proves the branch's company.
            e.HasAlternateKey(x => new { x.TenantId, x.CompanyId, x.Id });
            e.HasOne<Company>().WithMany().HasForeignKey(x => new { x.TenantId, x.CompanyId })
                .HasPrincipalKey(c => new { c.TenantId, c.CompanyId }).OnDelete(DeleteBehavior.Restrict);
            e.HasQueryFilter(BranchFilterName, b => BranchFilterOff || !BranchLimitedCompanyIds.Contains(b.CompanyId) || BranchAllowedIds.Contains(b.Id));
        });

        modelBuilder.Entity<UserCompanyAccess>(e =>
        {
            e.ToTable("user_company_access");
            e.HasIndex(x => new { x.TenantId, x.CompanyId });
            // Unique (tenant, user, company); branch access and workplaces hang under it.
            e.HasAlternateKey(x => new { x.TenantId, x.UserId, x.CompanyId });
            e.HasOne<Company>().WithMany().HasForeignKey(x => new { x.TenantId, x.CompanyId })
                .HasPrincipalKey(c => new { c.TenantId, c.CompanyId }).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserBranchAccess>(e =>
        {
            e.ToTable("user_branch_access");
            e.HasIndex(x => new { x.TenantId, x.UserId, x.BranchId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.CompanyId, x.BranchId });
            // Branch access exists only under the user's access to the branch's company.
            e.HasOne<UserCompanyAccess>().WithMany().HasForeignKey(x => new { x.TenantId, x.UserId, x.CompanyId })
                .HasPrincipalKey(a => new { a.TenantId, a.UserId, a.CompanyId }).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.CompanyId, x.BranchId })
                .HasPrincipalKey(b => new { b.TenantId, b.CompanyId, b.Id }).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserCompanyTotal>(e =>
        {
            e.ToTable("user_company_totals", t => t.HasCheckConstraint("ck_user_company_totals_count", "company_count >= 0"));
            e.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique();
        });

        modelBuilder.Entity<UserWorkplace>(e =>
        {
            e.ToTable("user_workplaces", t =>
                t.HasCheckConstraint("ck_user_workplaces_recent_company_ids", $"cardinality(recent_company_ids) <= {UserWorkplace.RecentLimit}"));
            e.Property(x => x.RecentCompanyIds).HasDefaultValueSql("'{}'::uuid[]");
            e.HasIndex(x => new { x.TenantId, x.UserId }).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.CompanyId });
            e.HasOne<UserCompanyAccess>().WithMany().HasForeignKey(x => new { x.TenantId, x.UserId, x.CompanyId })
                .HasPrincipalKey(a => new { a.TenantId, a.UserId, a.CompanyId }).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => new { x.TenantId, x.CompanyId, x.BranchId })
                .HasPrincipalKey(b => new { b.TenantId, b.CompanyId, b.Id }).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureAddress<T>(EntityTypeBuilder<T> e) where T : class
    {
        e.Property<string?>("AddressLine1").HasMaxLength(200);
        e.Property<string?>("AddressLine2").HasMaxLength(200);
        e.Property<string?>("City").HasMaxLength(100);
        e.Property<string?>("Emirate").HasMaxLength(20);
        e.Property<string?>("PoBox").HasMaxLength(20);
        e.Property<string>("Country").HasMaxLength(2);
        e.Property<string?>("AddressAr").HasMaxLength(400);
        e.Property<string?>("Phone").HasMaxLength(30);
        e.Property<string?>("Email").HasMaxLength(254);
    }
}

internal sealed class TenancyDbContextDesignFactory : IDesignTimeDbContextFactory<TenancyDbContext>
{
    public TenancyDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<TenancyDbContext>();
        DataRegistration.ConfigureNpgsql(options, "Host=localhost;Database=design", TenancyDbContext.SchemaName);
        return new TenancyDbContext(options.Options);
    }
}

/// <summary>The branch limits of the signed-in user (set once per request by the company scope
/// binder): in a company where they may work only in some branches, only those branches exist for
/// them. Empty for system work and for users who hold every branch of their companies.</summary>
public sealed class TenancyBranchScope
{
    private bool _set;

    public IReadOnlySet<Guid> LimitedCompanyIds { get; private set; } = new HashSet<Guid>();

    public IReadOnlySet<Guid> AllowedBranchIds { get; private set; } = new HashSet<Guid>();

    /// <summary>How many companies the workspace had when the request began (read with the company scope, in the same round trip);
    /// null when that read did not happen. A list uses it instead of asking again, which keeps the request's statements down.</summary>
    internal int? WorkspaceCompanies { get; set; }

    /// <summary>Set the limits once; a second call throws, so code later in the request cannot widen them.</summary>
    internal void Set(IEnumerable<Guid> limitedCompanies, IEnumerable<Guid> allowedBranches)
    {
        if (_set)
        {
            throw new InvalidOperationException("The branch scope of this request is already set.");
        }
        LimitedCompanyIds = limitedCompanies.ToHashSet();
        AllowedBranchIds = allowedBranches.ToHashSet();
        _set = true;
    }

    /// <summary>True when the user may work in this branch of this company (a company of their scope).</summary>
    public bool Allows(Guid companyId, Guid branchId) => !LimitedCompanyIds.Contains(companyId) || AllowedBranchIds.Contains(branchId);

    /// <summary>True when the user holds every branch of the company.</summary>
    public bool HoldsEveryBranch(Guid companyId) => !LimitedCompanyIds.Contains(companyId);
}

internal sealed class TenantLifecycle(TenancyDbContext db) : ITenantLifecycle
{
    public async Task SetSuspendedAsync(bool suspended, CancellationToken cancellationToken)
    {
        var tenant = await db.Tenants.SingleAsync(cancellationToken);
        tenant.Status = suspended ? TenantStatus.Suspended : TenantStatus.Active;
        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>The bound workspace, if it is active. Every authenticated request asks (the session
/// resolver refuses a suspended workspace), so it is one direct statement on the unit of work's
/// connection and transaction, under its row-level security and with the bound tenant named
/// explicitly as the second layer, rather than an EF query: on the request path EF's per-query
/// work and the context's start-up cost more than the statement itself.</summary>
internal sealed class TenantDirectory(ErpDbSession session) : ITenantDirectory, ISessionPrefetch
{
    // What the tenant binding read with the session (see ISessionPrefetch): handed to the first
    // GetCurrentAsync of the unit of work, which is the session resolver's own check, and then
    // forgotten, so every later call reads the row as it is by then.
    private bool _prefetched;
    private TenantInfo? _prefetchedTenant;

    NpgsqlBatchCommand? ISessionPrefetch.Command(Guid tenantId, Guid userId)
    {
        var command = new NpgsqlBatchCommand(Statement);
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("active", TenantStatus.Active);
        return command;
    }

    async Task ISessionPrefetch.ReadAsync(NpgsqlDataReader reader, CancellationToken cancellationToken)
    {
        _prefetchedTenant = await ReadTenantAsync(reader, cancellationToken);
        _prefetched = true;
    }

    private static async Task<TenantInfo?> ReadTenantAsync(NpgsqlDataReader reader, CancellationToken cancellationToken)
    {
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }
        var found = new TenantInfo(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4)) { TimeZone = reader.GetString(5) };
        if (await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("More than one workspace has the bound workspace's id.");
        }
        return found;
    }

    internal const string Statement = """
        SELECT t.id, t.code, t.name_en, t.name_ar, t.status, t.time_zone
          FROM tenancy.tenants t
         WHERE t.tenant_id = @tenant AND t.id = @tenant AND t.status = @active
        """;

    public async Task<TenantInfo?> GetCurrentAsync(CancellationToken cancellationToken)
    {
        if (!session.HasTenant)
        {
            return null;
        }
        if (_prefetched)
        {
            _prefetched = false;
            var first = _prefetchedTenant;
            _prefetchedTenant = null;
            return first;
        }
        await using var command = new NpgsqlCommand(Statement, session.Connection, session.Transaction);
        command.Parameters.AddWithValue("tenant", session.TenantId);
        command.Parameters.AddWithValue("active", TenantStatus.Active);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await ReadTenantAsync(reader, cancellationToken);
    }
}

/// <summary>Branches for other modules, through the tenancy context's company and branch filters (a
/// user limited to some branches of a company sees only those).</summary>
internal sealed class BranchDirectory(TenancyDbContext db) : IBranchDirectory
{
    public async Task<BranchInfo?> GetAsync(Guid branchId, CancellationToken cancellationToken) =>
        await db.Branches.AsNoTracking().Where(b => b.Id == branchId)
            .Select(b => new BranchInfo(b.Id, b.CompanyId, b.Code, b.NameEn, b.NameAr, b.IsActive))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<BranchInfo>> ListAsync(Guid companyId, CancellationToken cancellationToken) =>
        await db.Branches.AsNoTracking().Where(b => b.CompanyId == companyId).OrderBy(b => b.Code)
            .Select(b => new BranchInfo(b.Id, b.CompanyId, b.Code, b.NameEn, b.NameAr, b.IsActive))
            .ToListAsync(cancellationToken);
}

internal sealed class CompanyDirectory(TenancyDbContext db, ICompanyContext scope) : ICompanyDirectory
{
    public async Task<CompanyInfo?> GetAsync(Guid companyId, CancellationToken cancellationToken) =>
        await db.Companies.AsNoTracking().Where(c => c.Id == companyId)
            .Select(c => new CompanyInfo(c.Id, c.Code, c.LegalNameEn, c.LegalNameAr, c.BaseCurrency, c.FiscalYearStartMonth, c.FiscalYearStartDay, c.Country, c.IsActive))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<CompanyInfo>> ListAsync(CancellationToken cancellationToken) =>
        await db.Companies.AsNoTracking().OrderBy(c => c.Code)
            .Select(c => new CompanyInfo(c.Id, c.Code, c.LegalNameEn, c.LegalNameAr, c.BaseCurrency, c.FiscalYearStartMonth, c.FiscalYearStartDay, c.Country, c.IsActive))
            .ToListAsync(cancellationToken);

    public async Task<CompanyInfo?> GetWorkingAsync(CancellationToken cancellationToken) =>
        scope.ActiveCompanyId is { } id ? await GetAsync(id, cancellationToken) : null;
}
