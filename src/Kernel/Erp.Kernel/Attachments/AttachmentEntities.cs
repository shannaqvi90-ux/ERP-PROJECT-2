using System.Linq.Expressions;
using Erp.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Kernel.Attachments;

/// <summary>
/// Lets a module give files to one of its record kinds in one line, without writing the existence check and the seeding order
/// (p11, owner direction 2026-12-01: attachments are a kernel capability of every record, not a contacts feature). Existence and
/// the first records are read through the module's own database context, so the workspace's row-level security and the company
/// scope apply exactly as they do for the record itself. Usage:
/// <c>module.AttachmentRecord(AttachmentEntities.For&lt;MyDbContext, MyEntity&gt;("my.table", "my.menu.label", MyPermissions.Read, MyPermissions.Update, "/api/my/things", e =&gt; e.Name))</c>.
/// </summary>
public static class AttachmentEntities
{
    public static AttachmentRecordType For<TContext, TEntity, TKey>(string table, string labelKey, string readPermission, string writePermission, string listPath, Expression<Func<TEntity, TKey>> seedOrder, Expression<Func<TEntity, Guid?>>? company = null, bool seedEvery = false)
        where TContext : DbContext
        where TEntity : TenantEntity =>
        new(table, labelKey, readPermission, writePermission,
            Exists: async (services, id, cancellationToken) => await services.GetRequiredService<TContext>().Set<TEntity>().AsNoTracking().AnyAsync(e => e.Id == id, cancellationToken),
            FirstIds: async (services, count, cancellationToken) => await services.GetRequiredService<TContext>().Set<TEntity>().AsNoTracking()
                .OrderBy(seedOrder).ThenBy(e => e.Id).Select(e => e.Id).Take(count).ToListAsync(cancellationToken),
            ListPath: listPath,
            CompanyOf: company is null ? null : async (services, id, cancellationToken) =>
                await services.GetRequiredService<TContext>().Set<TEntity>().AsNoTracking().Where(e => e.Id == id).Select(company).FirstOrDefaultAsync(cancellationToken),
            SeedEvery: seedEvery);
}
