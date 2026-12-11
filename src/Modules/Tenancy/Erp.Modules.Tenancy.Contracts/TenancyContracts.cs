namespace Erp.Modules.Tenancy.Contracts;

/// <summary>Public facts about a tenant other modules may use.</summary>
public sealed record TenantInfo(Guid Id, string Code, string NameEn, string NameAr, string Status)
{
    /// <summary>The workspace's time zone (IANA), in which its documents show times.</summary>
    public string TimeZone { get; init; } = "Asia/Dubai";
}

/// <summary>Reads the current tenant (the one the unit of work is bound to). Other modules use
/// this instead of the tenancy tables.</summary>
public interface ITenantDirectory
{
    /// <summary>The tenant the current unit of work is bound to, or null if it is not active.</summary>
    Task<TenantInfo?> GetCurrentAsync(CancellationToken cancellationToken);
}

/// <summary>Stops and restarts every sign-in and session of the tenant the unit of work is bound to
/// (the platform module's suspend, close and reactivate use it).</summary>
public interface ITenantLifecycle
{
    Task SetSuspendedAsync(bool suspended, CancellationToken cancellationToken);
}

/// <summary>Finds workspaces across tenants for platform operators' commands. Needs the database administrator
/// connection, which only the operator's command line has, never the web application.</summary>
public interface IOperatorTenantDirectory
{
    /// <summary>The id of the workspace with this code, or null.</summary>
    Task<Guid?> FindAsync(string code, CancellationToken cancellationToken);

    /// <summary>Every workspace's id, code and name, by code.</summary>
    Task<IReadOnlyList<(Guid Id, string Code, string NameEn)>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Every workspace's id, code, names and sign-in status (<c>active</c> or <c>suspended</c>), by code.</summary>
    Task<IReadOnlyList<OperatorWorkspace>> ListWorkspacesAsync(CancellationToken cancellationToken);
}

/// <summary>One workspace as the platform operator's directory sees it.</summary>
public sealed record OperatorWorkspace(Guid Id, string Code, string NameEn, string NameAr, string Status);

/// <summary>A new workspace for the platform operator (the console and <c>tenant create</c>): the tenant, its first company and head
/// office, the Administrator role and the first administrator, written as the application role bound to the new tenant.</summary>
/// <param name="Code">2 to 40 lower-case letters, digits or hyphens, starting with a letter or digit.</param>
public sealed record NewWorkspace(string Code, string NameEn, string NameAr, string AdminEmail, string AdminName, string Language);

/// <summary>The created workspace and its first administrator's temporary password (shown once).</summary>
public sealed record CreatedWorkspace(Guid Id, string Code, string AdminEmail, string InitialPassword);

/// <summary>Why a new workspace was refused: a stable code (<c>tenancy.provision.&lt;code&gt;</c>) and its arguments.</summary>
public sealed class WorkspaceRefusedException(string code, params object[] args) : Exception(code)
{
    public string Code { get; } = code;
    public object[] Args { get; } = args;
}

/// <summary>Creates workspaces for platform operators (the operator console, p17). Needs the operator's directory
/// (<see cref="IOperatorTenantDirectory"/>) to refuse a code that is taken.</summary>
public interface IWorkspaceProvisioning
{
    /// <summary>Creates the workspace; the audit trail's correlation is <paramref name="correlation"/>. Throws
    /// <see cref="WorkspaceRefusedException"/> for invalid input or a code already taken.</summary>
    Task<CreatedWorkspace> CreateAsync(NewWorkspace workspace, string correlation, CancellationToken cancellationToken);
}

/// <summary>Public facts about a company other modules may use (for example the base currency
/// amounts are converted to, or the fiscal year a posting falls in).</summary>
public sealed record CompanyInfo(
    Guid Id,
    string Code,
    string LegalNameEn,
    string LegalNameAr,
    string BaseCurrency,
    int FiscalYearStartMonth,
    int FiscalYearStartDay,
    string Country,
    bool IsActive);

/// <summary>Reads the companies in the current company scope (the signed-in user's companies, or
/// every company for system work). Other modules use this instead of the tenancy tables.</summary>
public interface ICompanyDirectory
{
    /// <summary>A company in scope, or null (also for another tenant's or an out-of-scope company).</summary>
    Task<CompanyInfo?> GetAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>Every company in scope, by code.</summary>
    Task<IReadOnlyList<CompanyInfo>> ListAsync(CancellationToken cancellationToken);

    /// <summary>The company the user is working in now, or null.</summary>
    Task<CompanyInfo?> GetWorkingAsync(CancellationToken cancellationToken);
}

public static class TenancyPermissions
{
    public const string TenantRead = "tenancy.tenant.read";
    public const string TenantUpdate = "tenancy.tenant.update";
    public const string CompaniesRead = "tenancy.companies.read";
    public const string CompaniesCreate = "tenancy.companies.create";
    public const string CompaniesUpdate = "tenancy.companies.update";
    public const string BranchesRead = "tenancy.branches.read";
    public const string BranchesCreate = "tenancy.branches.create";
    public const string BranchesUpdate = "tenancy.branches.update";
    public const string AccessRead = "tenancy.access.read";
    public const string AccessUpdate = "tenancy.access.update";
    public const string WorkplaceRead = "tenancy.workplace.read";
    public const string WorkplaceSwitch = "tenancy.workplace.switch";

    public static readonly IReadOnlyList<string> All =
    [
        TenantRead, TenantUpdate, CompaniesRead, CompaniesCreate, CompaniesUpdate, BranchesRead, BranchesCreate, BranchesUpdate,
        AccessRead, AccessUpdate, WorkplaceRead, WorkplaceSwitch,
    ];
}

/// <summary>Another user's default (working) company as the caller sees it: the company they
/// chose or were given (null: none, their first active company by code is used), the companies of
/// the caller's scope they may work in, whether they also work in companies outside it, and the
/// version to send back with a change.</summary>
public sealed record UserWorkplaceInfo(Guid UserId, Guid? CompanyId, IReadOnlyList<CompanyInfo> Companies, bool CompaniesElsewhere, uint Version);

/// <summary>How setting another user's default company went.</summary>
public enum WorkplaceChange
{
    Done,

    /// <summary>The company is not one of the caller's the user may work in (or is inactive).</summary>
    CompanyNotAllowed,

    /// <summary>The user works in companies outside the caller's scope: their default may be one
    /// of those, so only someone who works in every one of their companies changes it.</summary>
    UserBeyondScope,

    /// <summary>The version sent is not the current one: someone changed it since.</summary>
    Stale,
}

/// <summary>Another user's default (working) company, for administrators (the user switches their
/// own in the top bar). Other modules use this instead of the tenancy tables.</summary>
public interface IUserWorkplaces
{
    Task<UserWorkplaceInfo> GetAsync(Guid userId, CancellationToken cancellationToken);

    Task<WorkplaceChange> SetAsync(Guid userId, Guid? companyId, uint version, CancellationToken cancellationToken);

    /// <summary>The users of the workspace who may work in a company outside the caller's company
    /// scope (the set-based <see cref="UserWorkplaceInfo.CompaniesElsewhere"/>, by the same count):
    /// none when the scope holds every company. Acting on such a user's account (a new password, an
    /// edit) would reach companies the caller does not work in.</summary>
    Task<IReadOnlyList<Guid>> WorkingElsewhereAsync(CancellationToken cancellationToken);
}

/// <summary>Public facts about a branch other modules may use (its code, printed in document
/// numbers that are counted per branch).</summary>
public sealed record BranchInfo(Guid Id, Guid CompanyId, string Code, string NameEn, string NameAr, bool IsActive);

/// <summary>Reads the branches the caller may see (every branch of the companies in scope, or only
/// the user's own branches where they work in some branches of a company). Other modules use this
/// instead of the tenancy tables.</summary>
public interface IBranchDirectory
{
    /// <summary>A branch the caller may see, or null (also for another tenant's or company's branch).</summary>
    Task<BranchInfo?> GetAsync(Guid branchId, CancellationToken cancellationToken);

    /// <summary>The branches of one company the caller may see, by code.</summary>
    Task<IReadOnlyList<BranchInfo>> ListAsync(Guid companyId, CancellationToken cancellationToken);
}

/// <summary>
/// Work another module does when a company is created, inside the same transaction (its default
/// settings for the new company, such as the company's document sequences). The tenancy module calls
/// every registered handler after it saved the company and its creator's access; a handler that
/// throws undoes the whole creation.
/// </summary>
public interface ICompanyCreatedHandler
{
    Task CompanyCreatedAsync(CompanyInfo company, CancellationToken cancellationToken);
}
