using System.Linq.Expressions;
using Erp.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Kernel.Attachments;

/// <summary>
/// Lets a module give files to one of its record kinds in one line, without writing the existence check and the seeding order
/// (p11, owner direction 2026-12-01: attachments are a kernel capability of every record, not a contacts feature). Existence and
/// the first records are read through the module's own database context, so the workspace's row-level security and the company
/// scope apply exactly as they do for the record itself.
/// Adding and deleting a record's files follows the record's own write rules (<see cref="AttachmentRecordType.WriteRefusal"/>): the
/// kernel's company, branch and workspace rules always, and <c>writeRule</c> for a rule the module adds for the kind. Usage:
/// <c>module.AttachmentRecord(AttachmentEntities.For&lt;MyDbContext, MyEntity&gt;("my.table", "my.menu.label", MyPermissions.Read, MyPermissions.Update, "/api/my/things", e =&gt; e.Name))</c>.
/// </summary>
public static class AttachmentEntities
{
    public static AttachmentRecordType For<TContext, TEntity, TKey>(string table, string labelKey, string readPermission, string writePermission, string listPath, Expression<Func<TEntity, TKey>> seedOrder, Expression<Func<TEntity, Guid>>? company = null,
        Func<IServiceProvider, TEntity, CancellationToken, Task<string?>>? writeRule = null)
        where TContext : DbContext
        where TEntity : TenantEntity =>
        new(table, labelKey, readPermission, writePermission,
            Exists: async (services, id, cancellationToken) => await services.GetRequiredService<TContext>().Set<TEntity>().AsNoTracking().AnyAsync(e => e.Id == id, cancellationToken),
            FirstIds: async (services, count, cancellationToken) => await services.GetRequiredService<TContext>().Set<TEntity>().AsNoTracking()
                .OrderBy(seedOrder).ThenBy(e => e.Id).Select(e => e.Id).Take(count).ToListAsync(cancellationToken),
            ListPath: listPath,
            IdsInCompanies: company is null ? null : async (services, companies, cancellationToken) =>
            {
                var records = services.GetRequiredService<TContext>().Set<TEntity>().AsNoTracking();
                if (companies is not null)
                {
                    var held = companies.ToArray();
                    records = records.Where(Expression.Lambda<Func<TEntity, bool>>(
                        Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(Guid)], Expression.Constant(held), company.Body), company.Parameters));
                }
                return await records.Select(e => e.Id).ToListAsync(cancellationToken);
            },
            // A file is added or deleted only where the record itself may be changed: the kernel's company, branch and workspace rules
            // for the row (those ModuleDbContext applies to the row's own writes), then the module's own rule for the kind, if any.
            WriteRefusal: async (services, id, scope, cancellationToken) =>
            {
                var row = await services.GetRequiredService<TContext>().Set<TEntity>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, cancellationToken);
                if (row is null)
                {
                    return null;
                }
                return scope.Refusal(row) ?? (writeRule is null ? null : await writeRule(services, row, cancellationToken));
            });
}
