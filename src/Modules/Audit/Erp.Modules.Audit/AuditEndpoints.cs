using System.ComponentModel;
using Erp.Kernel.Audit;
using Erp.Kernel.Data;
using Erp.Kernel.Http;
using Erp.Kernel.Lists;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Modules.Audit.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Audit;

/// <summary>One change of a record, as its history shows it.</summary>
/// <param name="Id">The change's own id (pass the last one shown as <c>before</c> for older changes).</param>
/// <param name="ActorId">The person who made it; null for work the system did.</param>
/// <param name="ActorName">Their name (a former user's: "Former user"), or the system's kind.</param>
/// <param name="ActorKind">user, seed, job or system.</param>
/// <param name="Action">insert (created, with every field's first value), update (each changed
/// field's old and new value) or delete (every field's last value).</param>
/// <param name="Changes">The fields, by name, with their old and new values as stored.</param>
public sealed record AuditEvent(
    Guid Id,
    DateTimeOffset OccurredAt,
    Guid? ActorId,
    string ActorName,
    string? ActorNameAr,
    string ActorKind,
    string Action,
    IReadOnlyList<AuditFieldChange> Changes);

/// <summary>A record's history, newest change first.</summary>
/// <param name="RecordType">The kind of record asked for (<c>schema.table</c>), or null for every kind.</param>
/// <param name="Items">The changes of this page.</param>
/// <param name="Next">Pass as <c>before</c> to read older changes; null when there are none.</param>
/// <param name="Names">Names of the records the values refer to by id, where the reader may read them.</param>
/// <param name="Fields">The tenant's own names (English, Arabic) and decimals of the custom fields the changes mention, by stored field name (<c>custom_fields.key</c>).</param>
public sealed record AuditHistory(string? RecordType, IReadOnlyList<AuditEvent> Items, Guid? Next, IReadOnlyDictionary<Guid, AuditRecordName> Names,
    IReadOnlyDictionary<string, AuditFieldLabel>? Fields = null);

/// <summary>A person the 'Changed by' filter offers.</summary>
/// <param name="Id">The person's id (the filter's actorId value).</param>
/// <param name="Name">Their name.</param>
/// <param name="NameAr">Their name in Arabic script, when they have one.</param>
/// <param name="Email">Their e-mail (tells two people of one name apart); only for a reader who may read users.</param>
public sealed record AuditPerson(Guid Id, string Name, string? NameAr, string? Email);

internal static class AuditEndpoints
{
    public const int DefaultTake = 50;
    public const int MaxTake = 200;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/log", Log)
            .WithName("audit.log.list")
            .WithSummary("The audit log: every recorded change of the business records the caller may read (each kind of record needs its own read permission as well, in the record's company), newest first, a page at a time: word search on the record's name, filters (actorId, actorKind, action, recordType, record, recordId, fields eq 'email', occurredAt), sort, keyset or offset paging and grouping (the list query contract).")
            .RequirePermission(AuditPermissions.LogRead);

        group.MapGet("/actors", Actors)
            .WithName("audit.actors.search")
            .WithSummary("The people the audit log's 'Changed by' filter offers: users of the workspace whose name (English or Arabic) or e-mail contains the search text, by name, at most 20 (default 10). An empty search answers the first people by name; the filter itself is actorId in the audit log's list query.")
            .RequirePermission(AuditPermissions.LogRead);

        group.MapGet("/log/{id:guid}", Change)
            .WithName("audit.log.get")
            .WithSummary("One change of the audit log with every field's old and new value as stored, and the names of the records its values refer to by id (where the caller may read them). A change the caller may not read does not exist for them (404).")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(AuditPermissions.LogRead);

        var catalog = ((IEndpointRouteBuilder)group).ServiceProvider.GetRequiredService<ModuleCatalog>();
        // Every kind of audited record is one of the log's record types: a module registered after
        // the audit module would have its changes in the trail but not in the log's choices.
        var listed = catalog.FindList(AuditLists.Log)?.Column("recordType")?.Choices?.Select(c => c.Value).ToHashSet() ?? [];
        var missing = catalog.AuditRecordTypes.Where(t => !t.FoldedIntoRecord && !listed.Contains(t.Table)).Select(t => t.Table).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException($"Register the audit module after the modules of {string.Join(", ", missing)} (their audited records are not among the audit log's record types).");
        }
        group.MapGet("/records/{id:guid}", History)
            .WithName("audit.history.get")
            .WithSummary("The history of one record, newest change first: who changed it, when, and each field's old and new value (a creation lists every first value, a deletion every last value). Besides the audit log's permission, the caller needs the permission that reads such records, in the record's company (and its branch, where they may work in only some): otherwise, as for an id that names nothing, the history is empty. With type (schema.table, as /api/lists/audit.log/definition names the kinds of records), only that kind's changes, and for rows a form shows by another record's id (a user's company access by the user's id) every row whose owner column held the id.")
            .RequirePermission(AuditPermissions.LogRead);
    }

    private static async Task<Results<Ok<ListPage<AuditLogRow>>, ProblemHttpResult>> Log(
        AuditReader reader, ModuleCatalog catalog, AuditTexts texts, [AsParameters] ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await AuditLog.PageAsync(reader, catalog, texts, request, http, cancellationToken);
        return result.Problem is { } problem ? problem : TypedResults.Ok(result.ToPage(r => r));
    }

    /// <summary>A name as the person search reads it: Arabic letter forms alike, marks and tatweel dropped, spaces collapsed.</summary>
    private static string Fold(string name)
    {
        var sb = new System.Text.StringBuilder(name.Length);
        var space = false;
        foreach (var c in name)
        {
            if (c is >= '\u064B' and <= '\u0652' or '\u0640')
            {
                continue;
            }
            if (char.IsWhiteSpace(c))
            {
                if (!space)
                {
                    sb.Append(' ');
                }
                space = true;
                continue;
            }
            space = false;
            sb.Append(c switch { '\u0623' or '\u0625' or '\u0622' or '\u0671' => '\u0627', '\u0649' or '\u06CC' => '\u064A', '\u0629' => '\u0647', _ => c });
        }
        return sb.ToString();
    }

    private static async Task<Ok<IReadOnlyList<AuditPerson>>> Actors(
        [FromQuery, Description("Part of the person's name or e-mail.")] string? search,
        [FromQuery, Description("Most people to answer, 1 to 20 (default 10).")] int? take,
        Erp.Modules.Identity.Contracts.IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var text = search?.Trim();
        if (text is { Length: > 100 })
        {
            text = text[..100];
        }
        var page = await users.SearchAsync(string.IsNullOrEmpty(text) ? null : text, 0, Math.Clamp(take ?? 10, 1, 20), cancellationToken, AuditLog.Language(http));
        // E-mails belong to whoever may read users: without that permission the person is found by name only
        // and shown without an e-mail, as the log shows its actors.
        var mayReadEmails = user.Has(Erp.Modules.Identity.Contracts.IdentityPermissions.UsersRead);
        IReadOnlyList<AuditPerson> people = [.. page.Items
            .Where(u => mayReadEmails || string.IsNullOrEmpty(text)
                        || Fold(u.DisplayName).Contains(Fold(text), StringComparison.OrdinalIgnoreCase) || (u.DisplayNameAr is { } ar && Fold(ar).Contains(Fold(text), StringComparison.OrdinalIgnoreCase)))
            .Select(u => new AuditPerson(u.Id, u.DisplayName, u.DisplayNameAr, mayReadEmails ? u.Email : null))];
        return TypedResults.Ok(people);
    }

    private static async Task<Results<Ok<AuditChange>, ProblemHttpResult>> Change(Guid id, AuditReader reader, ModuleCatalog catalog, AuditTexts texts,
        HttpContext http, CancellationToken cancellationToken)
    {
        var entry = await (await reader.VisibleAsync(reader.Db.AuditEntries.AsNoTracking(), cancellationToken))
            .Where(e => e.Uid == id).FirstOrDefaultAsync(cancellationToken);
        if (entry is null)
        {
            return Problems.NotFound(http);
        }
        var changes = await reader.ShownChangesAsync(entry, cancellationToken);
        var actors = await reader.ActorsAsync([entry.ActorId], cancellationToken);
        var names = AuditLog.Mentioned(changes, await reader.ReferencedNamesAsync(changes, cancellationToken));
        var labels = await AuditLog.CustomFieldLabelsAsync(http.RequestServices, changes, entry.RecordType, cancellationToken);
        return TypedResults.Ok(new AuditChange(AuditLog.Row(entry, changes, actors, names, catalog, texts, AuditLog.Language(http), labels), changes, names, labels));
    }

    private static async Task<Results<Ok<AuditHistory>, ProblemHttpResult>> History(Guid id,
        [FromQuery, Description("The kind of record (schema.table, for example identity.users); without it every change of the record, whatever its kind.")] string? type,
        [FromQuery, Description("The id of the last change shown: older changes follow it.")] Guid? before,
        [FromQuery, Description("Changes per page, 1 to 200 (default 50).")] int? take,
        AuditReader reader, ModuleCatalog catalog, HttpContext http, CancellationToken cancellationToken)
    {
        AuditRecordType? kind = null;
        if (!string.IsNullOrEmpty(type) && (kind = catalog.FindAuditRecordType(type)) is null)
        {
            return new Validator(http).Add("type", "auditRecordType").ToResult();
        }
        var size = Math.Clamp(take ?? DefaultTake, 1, MaxTake);
        var visible = await reader.VisibleAsync(reader.Db.AuditEntries.AsNoTracking(), cancellationToken);
        IQueryable<AuditEntry> rows;
        if (kind is null)
        {
            rows = visible.Where(e => e.RecordId == id);
        }
        else if (kind.OwnerField is { } owner)
        {
            // Rows shown by another record's id (a user's company access by the user): every row
            // whose owner column held the id, before or after the change.
            var ownerWas = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object> { [owner] = new { old = id } });
            var ownerIs = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object> { [owner] = new { @new = id } });
            var table = kind.Table;
            rows = visible.Where(e => e.RecordType == table && (e.RecordId == id || EF.Functions.JsonContains(e.Changes, ownerWas) || EF.Functions.JsonContains(e.Changes, ownerIs)));
        }
        else
        {
            var table = kind.Table;
            rows = visible.Where(e => e.RecordType == table && e.RecordId == id);
        }
        if (kind is { ParentKindField: { } parentKind, OwnerField: { } ownerColumn })
        {
            // The files of one record, asked for as the file kind: those of a company's or a branch's record the caller may read
            // are not in the trail at large (see AuditReader.VisibleAsync); they are here, for that record.
            foreach (var parent in reader.RestrictedKinds.Where(k => !string.IsNullOrEmpty(k)).ToList())
            {
                if (!await reader.MayReadFilesOfAsync(parent, id, cancellationToken))
                {
                    continue;
                }
                var table = kind.Table;
                string Held(string state) => System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    [parentKind] = new Dictionary<string, object> { [state] = parent },
                    [ownerColumn] = new Dictionary<string, object> { [state] = id },
                });
                var added = Held("new");
                var removed = Held("old");
                rows = rows.Concat(reader.Db.AuditEntries.AsNoTracking().Where(e => e.RecordType == table && (EF.Functions.JsonContains(e.Changes, added) || EF.Functions.JsonContains(e.Changes, removed))));
            }
        }
        if (kind is not null)
        {
            // Rows of kinds that name a parent record (an attachment names the record it is attached to):
            // those that name this record belong to its history too.
            foreach (var child in catalog.AuditRecordTypes.Where(c => c.ParentKindField is not null && c.ParentIdField is not null && c.Table != kind.Table))
            {
                string Pattern(string state) => System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    [child.ParentKindField!] = new Dictionary<string, object> { [state] = kind.Table },
                    [child.ParentIdField!] = new Dictionary<string, object> { [state] = id },
                });
                var added = Pattern("new");
                var removed = Pattern("old");
                var table = child.Table;
                // A kind of company records read in some companies only: the record's own files, when the record is one the caller may read.
                var source = reader.IsRestrictedKind(kind.Table) && await reader.MayReadFilesOfAsync(kind.Table, id, cancellationToken)
                    ? reader.Db.AuditEntries.AsNoTracking()
                    : visible;
                rows = rows.Concat(source.Where(e => e.RecordType == table && (EF.Functions.JsonContains(e.Changes, added) || EF.Functions.JsonContains(e.Changes, removed))));
            }
        }
        if (before is { } cursor)
        {
            // Only a change of this very record the caller may read continues its history; any other
            // id (one of another record, another company or another tenant) is refused the same way.
            var at = await rows.Where(e => e.Uid == cursor).Select(e => (DateTimeOffset?)e.OccurredAt).FirstOrDefaultAsync(cancellationToken);
            if (at is not { } time)
            {
                return new Validator(http).Add("before", "auditCursor").ToResult();
            }
            rows = rows.Where(e => e.OccurredAt < time || (e.OccurredAt == time && e.Uid.CompareTo(cursor) < 0));
        }
        var page = await rows.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Uid).Take(size + 1).ToListAsync(cancellationToken);
        Guid? next = null;
        if (page.Count > size)
        {
            page.RemoveAt(page.Count - 1);
            next = page[^1].Uid;
        }
        var texts = http.RequestServices.GetRequiredService<AuditTexts>();
        var actors = await reader.ActorsAsync(page.Select(e => e.ActorId), cancellationToken);
        var changes = new Dictionary<Guid, IReadOnlyList<AuditFieldChange>>();
        foreach (var e in page)
        {
            changes[e.Uid] = await reader.ShownChangesAsync(e, cancellationToken);
        }
        var names = await reader.ReferencedNamesAsync(changes.Values.SelectMany(c => c), cancellationToken);
        var items = page.Select(e =>
        {
            var (name, nameAr) = AuditLog.ActorName(e.ActorId, e.ActorKind, actors, texts);
            return new AuditEvent(e.Uid, e.OccurredAt, e.ActorId, name, nameAr, e.ActorKind, e.Action, changes[e.Uid]);
        }).ToList();
        var fieldLabels = await AuditLog.CustomFieldLabelsAsync(http.RequestServices, changes.Values.SelectMany(c => c), kind?.Table, cancellationToken);
        return TypedResults.Ok(new AuditHistory(kind?.Table, items, next, names, fieldLabels));
    }
}
