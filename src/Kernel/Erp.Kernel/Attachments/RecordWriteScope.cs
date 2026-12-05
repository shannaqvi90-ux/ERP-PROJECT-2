using Erp.Kernel.Data;
using Erp.Kernel.Security;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Kernel.Attachments;

/// <summary>
/// Where a request may change records, as the kernel's write rules see it (critic p11 round 4: a user who held
/// tenancy.companies.update in the Dubai LLC only, and read the JAFZA FZE, added and deleted the JAFZA trade-licence copies).
/// The same three rules <see cref="ModuleDbContext"/> applies to every write of a row:
/// <list type="bullet">
/// <item>a company-owned row (<see cref="ICompanyOwned"/>) only in a company where the permission is held (a role given in
/// company X counts only in X: <see cref="ICompanyPermissionScope.PermitsCompany"/>);</item>
/// <item>a row every branch of its company shares (<see cref="ICompanyWide"/>) only by someone who works in every branch of it;</item>
/// <item>a row every company of the workspace shares (<see cref="IWorkspaceWide"/>) only by someone who works in every company and
/// every branch, with the permission held everywhere.</item>
/// </list>
/// Files of a record are part of the record: adding or deleting one is a change of the record, so the attachments endpoints ask
/// this scope (with the record's own module rules on top) before they write a file row, which itself has no company column.
/// </summary>
public sealed class RecordWriteScope
{
    private readonly Func<Guid, bool> _permitsCompany;
    private readonly Func<Guid, bool> _holdsEveryBranch;
    private readonly bool _holdsWholeWorkspace;

    private RecordWriteScope(Func<Guid, bool> permitsCompany, Func<Guid, bool> holdsEveryBranch, bool holdsWholeWorkspace)
    {
        _permitsCompany = permitsCompany;
        _holdsEveryBranch = holdsEveryBranch;
        _holdsWholeWorkspace = holdsWholeWorkspace;
    }

    /// <summary>The scope of a request that writes: its unit of work is already limited to the companies where the endpoint's
    /// permission is held (the session authentication handler did it), so the session answers for it.</summary>
    public static RecordWriteScope OfWritingRequest(IServiceProvider services)
    {
        var tenant = services.GetRequiredService<ITenantContext>();
        var companies = tenant as ICompanyContext;
        var permission = tenant as ICompanyPermissionScope;
        return new RecordWriteScope(
            id => companies?.AllowsCompany(id) == true && (permission is null || permission.PermitsCompany(id)),
            id => companies?.HoldsEveryBranch(id) == true,
            tenant is IWorkspaceScope { HoldsWholeWorkspace: true });
    }

    /// <summary>The scope a write needing <paramref name="permission"/> would have, asked from a request that only reads (the list of a
    /// record's files says whether the screen may offer Add files and Delete). Null when the caller does not hold the permission in the
    /// company they work in now: the write endpoint would refuse it before anything else.</summary>
    public static async Task<RecordWriteScope?> ForPermissionAsync(IServiceProvider services, string permission, CancellationToken cancellationToken)
    {
        var user = services.GetRequiredService<ICurrentUser>();
        if (!user.Has(permission))
        {
            return null;
        }
        var held = await services.GetRequiredService<ICompanyPermissions>().CompaniesAsync(permission, cancellationToken);
        var tenant = services.GetRequiredService<ITenantContext>();
        var companies = tenant as ICompanyContext;
        return new RecordWriteScope(
            id => companies?.AllowsCompany(id) == true && (held is null || held.Contains(id)),
            id => companies?.HoldsEveryBranch(id) == true,
            // A reading request's unit of work is limited by the read permission; the whole workspace needs the write one everywhere too.
            held is null && tenant is IWorkspaceScope { HoldsWholeWorkspace: true });
    }

    /// <summary>The problem code (answered 403) a change of <paramref name="row"/> is refused with under the kernel's rules, or null when
    /// it may be changed. The codes are the kernel's own (<see cref="CompanyPermissionWriteException.Code"/>,
    /// <see cref="CrossBranchWriteException.DefaultCode"/>, <see cref="CrossBranchWriteException.WorkspaceCode"/>), each with an
    /// English and an Arabic message.</summary>
    public string? Refusal(object row)
    {
        if (row is ICompanyOwned owned && !_permitsCompany(owned.CompanyId))
        {
            return CompanyPermissionWriteException.Code;
        }
        if (row is ICompanyWide shared && !_holdsEveryBranch(shared.CompanyId))
        {
            return CrossBranchWriteException.DefaultCode;
        }
        if (row is IWorkspaceWide && !_holdsWholeWorkspace)
        {
            return CrossBranchWriteException.WorkspaceCode;
        }
        return null;
    }
}
