using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Modules.Identity.Auth;
using Erp.Modules.Identity.Users;
using Erp.Modules.Tenancy.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Identity;

/// <summary>
/// Identity's own record rules for files attached to users and roles (p11's <c>writeRule</c> extension point of
/// <see cref="Erp.Kernel.Attachments.AttachmentEntities"/>). A file is part of its record (docs/decisions/p11-attachments-record-write-rules.md),
/// so adding or deleting one is refused exactly where changing the record itself is refused, with the same problem code
/// (critic p11 round 5: a clerk refused a change of the Administrator's account, the Administrator role and the Company manager
/// role still added and deleted files on them). See docs/decisions/p03-identity-file-write-rules.md.
/// </summary>
internal static class IdentityFileRules
{
    /// <summary>
    /// Why the caller may not change this user's files, or null: the rule of the user's own edit (PUT /api/identity/users/{id}),
    /// <see cref="UserAccess.RefusalAsync"/>. A user who holds roles in, or works in, a company the caller does not work in is
    /// refused (<c>identity.userBeyondOwnCompanies</c>, <c>identity.userWorksBeyondOwnCompanies</c>), and so is one holding any
    /// permission the caller does not hold where the user holds it (<c>identity.userBeyondOwn</c>). The caller's own record is
    /// theirs to change (their name, language, files), as the edit allows.
    /// </summary>
    public static async Task<string?> UserRefusalAsync(IServiceProvider services, User user, CancellationToken cancellationToken)
    {
        var caller = services.GetRequiredService<ICurrentUser>();
        if (user.Id == caller.UserId)
        {
            return null;
        }
        var db = services.GetRequiredService<IdentityDbContext>();
        var catalog = services.GetRequiredService<ModuleCatalog>();
        var callerGrants = await GrantQueries.ForCallerAsync(db, caller, catalog, cancellationToken);
        return await UserAccess.RefusalAsync(db, catalog, user.Id, callerGrants, services.GetRequiredService<IUserWorkplaces>(), cancellationToken);
    }

    /// <summary>
    /// Why the caller may not change this role's files, or null: only someone who holds everything the role grants, in every
    /// company, as for the role's own edit (PUT /api/identity/roles/{id}, <c>identity.roleBeyondOwn</c>). A system role's name and
    /// permissions are maintained by the platform and no one edits them; its files (a document about who holds it, say) are
    /// changed only by someone holding everything it grants (the workspace's administrators), and anyone else is refused with the
    /// code its edit answers them, <c>identity.systemRole</c>.
    /// </summary>
    public static async Task<string?> RoleRefusalAsync(IServiceProvider services, Role role, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<IdentityDbContext>();
        var held = await GrantQueries.ForCallerAsync(db, services.GetRequiredService<ICurrentUser>(), services.GetRequiredService<ModuleCatalog>(), cancellationToken);
        return held.CoversAll(role.Permissions, null) ? null : role.IsSystem ? "identity.systemRole" : "identity.roleBeyondOwn";
    }
}
