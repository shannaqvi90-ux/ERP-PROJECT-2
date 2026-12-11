using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Erp.Kernel.Http;
using Erp.Kernel.Security;
using Erp.Kernel.Seeding;
using Erp.Modules.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Tenancy.Provisioning;

/// <summary>
/// Creates a customer workspace for a platform operator (<c>tenant create</c> and the operator console, p17): the tenant,
/// its first company and head office, the Administrator role and the first administrator, written as the application role
/// bound to the new tenant (row-level security and the audit trail apply). The first administrator's password is random,
/// shown once and temporary: their first sign-in asks for one of their own.
/// </summary>
internal sealed partial class WorkspaceProvisioning(SeedRunner seeds, IOperatorTenantDirectory directory) : IWorkspaceProvisioning
{
    public async Task<CreatedWorkspace> CreateAsync(NewWorkspace workspace, string correlation, CancellationToken cancellationToken) =>
        await CreateAsync(workspace, null, correlation, cancellationToken);

    /// <summary>As <see cref="CreateAsync(NewWorkspace, string, CancellationToken)"/>, with the initial password given
    /// (the command line's ERP_TENANT_ADMIN_PASSWORD) instead of a random one.</summary>
    public async Task<CreatedWorkspace> CreateAsync(NewWorkspace workspace, string? password, string correlation, CancellationToken cancellationToken)
    {
        var code = (workspace.Code ?? "").Trim().ToLowerInvariant();
        var nameEn = (workspace.NameEn ?? "").Trim();
        var nameAr = (workspace.NameAr ?? "").Trim();
        var email = (workspace.AdminEmail ?? "").Trim();
        var adminName = (workspace.AdminName ?? "").Trim();
        var language = string.IsNullOrWhiteSpace(workspace.Language) ? "en" : workspace.Language.Trim();
        if (!CodeRegex().IsMatch(code)) throw new WorkspaceRefusedException("code");
        if (nameEn.Length is 0 or > 200) throw new WorkspaceRefusedException("nameEn");
        if (nameAr.Length is 0 or > 200) throw new WorkspaceRefusedException("nameAr");
        if (!Validator.IsEmail(email)) throw new WorkspaceRefusedException("adminEmail");
        if (adminName.Length is 0 or > 200) throw new WorkspaceRefusedException("adminName");
        if (language is not ("en" or "ar")) throw new WorkspaceRefusedException("language");
        // Answered plainly before anything is written (the unique index still decides a race).
        if (await directory.FindAsync(code, cancellationToken) is not null)
        {
            throw new WorkspaceRefusedException("codeTaken", code);
        }
        if (string.IsNullOrEmpty(password))
        {
            password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(15)).Replace('+', '-').Replace('/', '_');
        }
        if (password.Length is < PasswordHasher.MinLength or > PasswordHasher.MaxLength)
        {
            throw new WorkspaceRefusedException("password", PasswordHasher.MinLength, PasswordHasher.MaxLength);
        }
        var id = Guid.CreateVersion7();
        var tenant = new SeedTenant(id, code, nameEn, nameAr, email[(email.IndexOf('@') + 1)..], null, 0,
            new SeedAdministrator(email, adminName, language, password));
        try
        {
            await seeds.RunAsync(SeedPlan.Provision(tenant), cancellationToken, correlation);
        }
        catch (Exception error) when (error is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }
                                          or PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new WorkspaceRefusedException("codeTaken", code);
        }
        return new CreatedWorkspace(id, code, email, password);
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,39}$")]
    private static partial Regex CodeRegex();
}
