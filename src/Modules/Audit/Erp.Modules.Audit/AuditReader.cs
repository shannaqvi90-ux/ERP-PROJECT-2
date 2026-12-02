using System.Linq.Expressions;
using System.Text.Json;
using Erp.Kernel.Audit;
using Erp.Kernel.Data;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Modules.Identity.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Audit;

/// <summary>Values the capture trigger writes in place of a secret.</summary>
public static class AuditValues
{
    public const string Redacted = "[redacted]";
}

/// <summary>One field of one change: its stored name and its value before and after (raw JSON:
/// text, number, flag, list or nothing).</summary>
public sealed record AuditFieldChange(string Field, JsonElement? Old, JsonElement? New);

/// <summary>A record's name in English and, when it has one, in Arabic script.</summary>
public sealed record AuditRecordName(string Name, string? NameAr)
{
    public string For(string language) => language == "ar" && !string.IsNullOrWhiteSpace(NameAr) ? NameAr : Name;
}

/// <summary>Who made a change, as the trail shows them.</summary>
public sealed record AuditActor(Guid? Id, string Kind, string? Name, string? NameAr);

/// <summary>
/// Reads the audit trail for one request. Row-level security already limits it to the tenant and to
/// the companies of the request's scope (the <c>audit_company_scope</c> policy); on top of that a
/// reader sees the changes of a kind of record only when they hold its read permission, and of a
/// record of a company only in a company where they hold it (<see cref="VisibleAsync"/>): the
/// history of a record tells everything it ever held.
/// </summary>
public sealed class AuditReader(KernelDbContext db, ModuleCatalog catalog, ICurrentUser user, ICompanyPermissions places, IUserDirectory users, ICompanyContext scope, IServiceProvider services)
{
    public KernelDbContext Db => db;

    /// <summary>The kinds of records the caller may read, each with the companies where they may
    /// (null: everywhere).</summary>
    public Task<IReadOnlyList<(AuditRecordType Type, IReadOnlySet<Guid>? Companies)>> ReadableTypesAsync(CancellationToken cancellationToken) =>
        readableTypes ??= ReadTypesAsync(cancellationToken);

    // The reader is scoped to one request, in which the caller's permissions do not change: a print
    // or export reads the log page by page, and each page asked the permission store again for every
    // kind of record (twice a page); one answer serves the request.
    private Task<IReadOnlyList<(AuditRecordType Type, IReadOnlySet<Guid>? Companies)>>? readableTypes;

    private async Task<IReadOnlyList<(AuditRecordType Type, IReadOnlySet<Guid>? Companies)>> ReadTypesAsync(CancellationToken cancellationToken)
    {
        var readable = new List<(AuditRecordType, IReadOnlySet<Guid>?)>();
        foreach (var type in catalog.AuditRecordTypes)
        {
            if (type.ParentKindField is not null)
            {
                // A row that belongs to a record of another kind (a file attached to it) is as private as that record:
                // readable when the caller may read some kind of record that takes files, then only for those kinds.
                var parents = ReadableParents(type);
                foreach (var parent in catalog.AttachmentRecordTypes.Where(r => parents.Contains(r.Table) && r.IdsInCompanies is not null))
                {
                    // A kind of company records (a company, a branch): the changes of a file say which record it belongs to but name no
                    // company, so they are not listed in the trail at large for a caller who reads the kind in some companies only
                    // (the permission) or works in some only (the scope); they show in the history of the record, which is checked
                    // against the records the caller may read (<see cref="MayReadFilesOfAsync"/>).
                    var held = await places.CompaniesAsync(parent.ReadPermission, cancellationToken);
                    if (held is not null || !scope.AllCompanies)
                    {
                        restrictedParents[parent.Table] = held;
                    }
                }
                if (parents.Count > 0)
                {
                    readable.Add((type, null));
                }
                continue;
            }
            if (!user.Has(type.ReadPermission))
            {
                continue;
            }
            readable.Add((type, await places.CompaniesAsync(type.ReadPermission, cancellationToken)));
        }
        return readable;
    }

    /// <summary>The kinds of record (<c>schema.table</c>) a row of a kind with a parent may belong to for the caller to read it:
    /// the kinds that take files whose read permission the caller holds.</summary>
    private List<string> ReadableParents(AuditRecordType type) =>
        type.ParentKindField is null ? [] : [.. catalog.AttachmentRecordTypes.Where(r => user.Has(r.ReadPermission)).Select(r => r.Table)];

    /// <summary>The kinds of company records that take files which the caller reads in some companies only (the companies, null: all
    /// those of their scope); filled by <see cref="ReadableTypesAsync"/>.</summary>
    private readonly Dictionary<string, IReadOnlySet<Guid>?> restrictedParents = [];

    private bool AllParentsReadable(AuditRecordType type) =>
        ReadableParents(type) is var parents && parents.Count == catalog.AttachmentRecordTypes.Count() && restrictedParents.Count == 0;

    /// <summary>Whether the caller may read the changes of the files of one record of a kind that takes files: the kind's
    /// records the caller may read (in the companies they hold its permission in, within their scope) include it. False for a kind that is
    /// not restricted (its files' changes are read through <see cref="VisibleAsync"/>).</summary>
    public async Task<bool> MayReadFilesOfAsync(string kind, Guid id, CancellationToken cancellationToken)
    {
        await ReadableTypesAsync(cancellationToken);
        if (!restrictedParents.TryGetValue(kind, out var held))
        {
            return false;
        }
        var parent = catalog.AttachmentRecordTypes.First(r => r.Table == kind);
        return (await parent.IdsInCompanies!(services, held, cancellationToken)).Contains(id);
    }

    /// <summary>The kinds of company records whose files' changes <see cref="VisibleAsync"/> leaves out of the trail at large.</summary>
    public bool IsRestrictedKind(string kind) => restrictedParents.ContainsKey(kind);

    /// <summary>Those kinds (see <see cref="IsRestrictedKind"/>).</summary>
    public IReadOnlyCollection<string> RestrictedKinds => restrictedParents.Keys;

    /// <summary>The audit rows among <paramref name="source"/> the caller may read (see the class).</summary>
    public async Task<IQueryable<AuditEntry>> VisibleAsync(IQueryable<AuditEntry> source, CancellationToken cancellationToken)
    {
        var readable = await ReadableTypesAsync(cancellationToken);
        // A kind with a parent whose every possible parent kind the caller may read needs no look into the row's changes: it is
        // read as a plain kind (the usual case, and the one the database answers from its indexes).
        var everywhere = readable.Where(r => r.Companies is null && (r.Type.ParentKindField is null || AllParentsReadable(r.Type))).Select(r => r.Type.Table).ToArray();
        var row = Expression.Parameter(typeof(AuditEntry), "e");
        var recordType = Expression.Property(row, nameof(AuditEntry.RecordType));
        var company = Expression.Property(row, nameof(AuditEntry.RecordCompanyId));
        // The caller's kinds and companies reach SQL as parameters (values of a closure, as a lambda's
        // captured variables do), so one query shape serves every caller from EF Core's query cache.
        Expression condition = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(string)],
            Captured(everywhere), recordType);
        foreach (var (type, companies) in readable.Where(r => r.Companies is not null))
        {
            // This kind of record, of no company or of a company where the permission is held.
            var ids = companies!.Select(c => (Guid?)c).ToArray();
            var inCompany = Expression.OrElse(
                Expression.Equal(company, Expression.Constant(null, typeof(Guid?))),
                Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(Guid?)], Captured(ids), company));
            condition = Expression.OrElse(condition, Expression.AndAlso(Expression.Equal(recordType, Captured(type.Table)), inCompany));
        }
        foreach (var (type, _) in readable.Where(r => r.Type.ParentKindField is not null && !AllParentsReadable(r.Type)))
        {
            // Rows of a kind with a parent: those whose parent kind (as added or as removed) the caller may read.
            var table = type.Table;
            Expression parents = Expression.Constant(false);
            foreach (var parent in ReadableParents(type))
            {
                foreach (var state in new[] { "new", "old" })
                {
                    var pattern = System.Text.Json.JsonSerializer.Serialize(
                        new Dictionary<string, object> { [type.ParentKindField!] = new Dictionary<string, object> { [state] = parent } });
                    Expression<Func<AuditEntry, bool>> has = e => EF.Functions.JsonContains(e.Changes, pattern);
                    if (restrictedParents.ContainsKey(parent))
                    {
                        continue;
                    }
                    Expression named = new ParameterReplacer(has.Parameters[0], row).Visit(has.Body);
                    parents = Expression.OrElse(parents, named);
                }
            }
            condition = Expression.OrElse(condition, Expression.AndAlso(Expression.Equal(recordType, Captured(table)), parents));
        }
        var visible = source.Where(Expression.Lambda<Func<AuditEntry, bool>>(condition, row));
        // Branches (the second layer of a company): in a company where the reader may work in only
        // some branches, a branch they may not work in does not exist for them, nor does anything of
        // it (a row whose branch_id names it), so its history does not either. Rows of the company
        // as a whole (the company's own record, its access rows) stay readable.
        var limited = scope.AllCompanies ? [] : scope.CompanyIds.Where(c => !scope.HoldsEveryBranch(c)).Select(c => (Guid?)c).ToArray();
        if (limited.Length == 0)
        {
            return visible;
        }
        var branches = scope.BranchIds.Select(b => (Guid?)b).ToArray();
        var branchKinds = catalog.AuditRecordTypes.Where(t => t.RecordIsBranch).Select(t => t.Table).ToArray();
        return visible.Where(e => e.RecordCompanyId == null || !limited.Contains(e.RecordCompanyId)
                                  || (branchKinds.Contains(e.RecordType)
                                      ? branches.Contains(e.RecordId)
                                      : e.RecordBranchId == null || branches.Contains(e.RecordBranchId)));
    }

    /// <summary>A value as a closure's member: EF Core sends it as a parameter (a constant would be
    /// part of the query's shape, compiled again for every new array).</summary>
    private static MemberExpression Captured<T>(T value) =>
        Expression.Property(Expression.Constant(new Box<T>(value)), nameof(Box<T>.Value));

    private sealed record Box<T>(T Value);

    private sealed class ParameterReplacer(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }

    /// <summary>The fields one audit row records, by field name.</summary>
    public static IReadOnlyList<AuditFieldChange> Changes(AuditEntry entry)
    {
        var changes = new List<AuditFieldChange>();
        foreach (var field in entry.Changes.RootElement.EnumerateObject())
        {
            JsonElement? old = field.Value.TryGetProperty("old", out var o) ? o.Clone() : null;
            JsonElement? @new = field.Value.TryGetProperty("new", out var n) ? n.Clone() : null;
            changes.Add(new AuditFieldChange(field.Name, old, @new));
        }
        return changes.OrderBy(c => c.Field, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The fields one audit row records, as this reader may see them: a row of a kind the caller reads only in some
    /// companies (a user's working company, read where they hold the access permission) names company and branch ids
    /// of other companies in its old values (the company the user worked in before) and its recent companies. Those
    /// ids, of companies where the caller holds no such permission, are shown as empty: the history of a record in
    /// company X must not tell a reader who holds the permission only in X which other companies exist.
    /// </summary>
    public async Task<IReadOnlyList<AuditFieldChange>> ShownChangesAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        var changes = Changes(entry);
        var readable = (await ReadableTypesAsync(cancellationToken)).FirstOrDefault(r => r.Type.Table == entry.RecordType);
        if (readable.Companies is not { } allowed)
        {
            return changes;
        }
        bool Held(JsonElement? value) =>
            value is not { ValueKind: JsonValueKind.String } text || !Guid.TryParse(text.GetString(), out var id) || allowed.Contains(id);
        static JsonElement Empty() => JsonSerializer.SerializeToElement<string?>(null);
        var company = changes.FirstOrDefault(c => c.Field == "company_id");
        var oldCompanyHeld = company is null || Held(company.Old);
        var shown = new List<AuditFieldChange>(changes.Count);
        foreach (var change in changes)
        {
            shown.Add(change.Field switch
            {
                "company_id" => change with { Old = Held(change.Old) ? change.Old : Empty(), New = Held(change.New) ? change.New : Empty() },
                "branch_id" when !oldCompanyHeld => change with { Old = Empty() },
                "recent_company_ids" => change with { Old = HeldIds(change.Old, allowed), New = HeldIds(change.New, allowed) },
                _ => change,
            });
        }
        return shown;
    }

    private static JsonElement? HeldIds(JsonElement? value, IReadOnlySet<Guid> allowed)
    {
        if (value is not { ValueKind: JsonValueKind.Array } list)
        {
            return value;
        }
        var kept = list.EnumerateArray().Where(i => i.ValueKind != JsonValueKind.String || !Guid.TryParse(i.GetString(), out var id) || allowed.Contains(id)).ToList();
        return kept.Count == list.GetArrayLength() ? value : JsonSerializer.SerializeToElement(kept);
    }

    /// <summary>Who made each change: a person by their name now (from identity), a person the
    /// workspace no longer has as a former user, work the system did by its kind.</summary>
    public async Task<IReadOnlyDictionary<Guid, UserSummary>> ActorsAsync(IEnumerable<Guid?> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.OfType<Guid>().Distinct().ToList();
        return wanted.Count == 0 ? new Dictionary<Guid, UserSummary>() : await users.GetAsync(wanted, cancellationToken);
    }

    private readonly Dictionary<Guid, AuditRecordName?> knownNames = [];

    /// <summary>
    /// The names of the records that values in <paramref name="changes"/> refer to by id (a role id
    /// in a user's roles, the company of a branch), as the audit trail last named them, among the
    /// kinds of records the caller may read; ids of anything else stay ids.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, AuditRecordName>> ReferencedNamesAsync(IEnumerable<AuditFieldChange> changes, CancellationToken cancellationToken)
    {
        var ids = new HashSet<Guid>();
        void Collect(JsonElement? value)
        {
            if (value is not { } v)
            {
                return;
            }
            if (v.ValueKind == JsonValueKind.String && Guid.TryParse(v.GetString(), out var id))
            {
                ids.Add(id);
            }
            else if (v.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in v.EnumerateArray())
                {
                    Collect(item);
                }
            }
        }
        foreach (var change in changes.Where(c => c.Field != "id"))
        {
            Collect(change.Old);
            Collect(change.New);
        }
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, AuditRecordName>();
        }
        // An id read once in this request (found or not) is not read again: a printed log asks page
        // after page, and the same company, role and user ids recur in them.
        var names = new Dictionary<Guid, AuditRecordName>();
        foreach (var id in ids)
        {
            if (knownNames.TryGetValue(id, out var known))
            {
                if (known is not null)
                {
                    names[id] = known;
                }
            }
        }
        var asked = ids.Where(i => !knownNames.ContainsKey(i)).Take(500).ToList();
        if (asked.Count == 0)
        {
            return names;
        }
        var wanted = asked.Select(i => (Guid?)i).ToArray();
        var named = await (await VisibleAsync(db.AuditEntries.AsNoTracking(), cancellationToken))
            .Where(e => wanted.Contains(e.RecordId) && e.RecordLabel != null)
            .OrderByDescending(e => e.OccurredAt)
            .Select(e => new { e.RecordId, e.RecordLabel, e.RecordLabelAr })
            .Take(2000)
            .ToListAsync(cancellationToken);
        foreach (var id in asked)
        {
            knownNames[id] = null;
        }
        foreach (var n in named)
        {
            var name = new AuditRecordName(n.RecordLabel!, n.RecordLabelAr);
            if (knownNames[n.RecordId!.Value] is null)
            {
                knownNames[n.RecordId.Value] = name;
                names[n.RecordId.Value] = name;
            }
        }
        return names;
    }
}
