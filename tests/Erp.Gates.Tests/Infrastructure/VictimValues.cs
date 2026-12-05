using Erp.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Gates.Tests.Infrastructure;

/// <summary>
/// Tenant B's real values, read from the database with the superuser: every id (uuid primary key)
/// and every text value of every tenant table that tenant A does not also hold (e-mails, names,
/// codes, hashes, canary-bearing text). The G1 attack sends each of them, as tenant A, through
/// every documented route, query and body parameter, so an endpoint that looks something up by
/// e-mail, code or name without the tenant is found, not only one that trusts an id.
/// </summary>
public sealed class VictimValues
{
    /// <summary>Text values per column kept, so a large table cannot crowd out the others.</summary>
    private const int PerColumn = 8;

    public required IReadOnlyList<Guid> Ids { get; init; }

    /// <summary>Up to five ids of every tenant table plus the tenant id: what the parameter
    /// attack sends where an id is expected (one id per table is enough to expose a lookup that
    /// ignores the tenant; five allows for rows of different kinds).</summary>
    public required IReadOnlyList<Guid> IdSample { get; init; }

    /// <summary>A small cross-section (tenant id and code, one id per table, one value per text
    /// column) for parameters the app does not document and catch-all routes.</summary>
    public required IReadOnlyList<string> Probe { get; init; }

    /// <summary>B-only text values (never the bare canary).</summary>
    public required IReadOnlyList<string> Strings { get; init; }

    /// <summary>Extra leak markers: B-only text values long enough to be unmistakable (password
    /// hashes, e-mails, names), outside the audit trail whose correlation ids look like trace ids,
    /// and not contained in any row of the other tenant.</summary>
    public required IReadOnlyList<string> Markers { get; init; }

    /// <summary>Where each text value was read: its table and column (the class a value stands for
    /// when a parameter's values are sent as representatives of their classes).</summary>
    public IReadOnlyDictionary<string, string> StringClasses { get; init; } = new Dictionary<string, string>();

    /// <summary>How many long B-only values were left out of the markers because each equals a
    /// string the product ships to every tenant (<see cref="ProductStrings"/>). They are still sent
    /// as attack values; they only cannot prove a leak.</summary>
    public int ProductTextMarkersLeftOut { get; init; }

    /// <summary>How many long B-only values were left out of the markers because each equals a key the
    /// product defines for every workspace (<see cref="Erp.Kernel.Modules.ModuleCatalog.ProductKeys"/>: a
    /// declared catalogue's key such as a notification kind, a permission, a list, report or record kind):
    /// the other tenant receives the same key whatever data it holds (p13 r1: identity.invitation, a
    /// notification kind's code in tenant B's preferences, taken for tenant B's data in every answer of
    /// the preferences endpoint). Read from the running app's registrations, never from a list of strings.
    /// They are still sent as attack values.</summary>
    public int CatalogueKeyMarkersLeftOut { get; init; }

    /// <summary>The markers without those equal to a product key (trimmed, any letter case), distinct and
    /// in order, and how many were left out. A value that only contains a key, plus anything else, stays.</summary>
    public static List<string> LeaveOutProductKeys(IEnumerable<string> markers, IReadOnlySet<string> productKeys, out int leftOut)
    {
        var keys = new HashSet<string>(productKeys.Select(k => k.Trim()), StringComparer.OrdinalIgnoreCase);
        var distinct = markers.Distinct(StringComparer.Ordinal).ToList();
        var kept = distinct.Where(m => !keys.Contains(m.Trim())).ToList();
        leftOut = distinct.Count - kept.Count;
        return kept;
    }

    /// <summary>Sampled ids then every text value.</summary>
    public IEnumerable<string> All => IdSample.Select(i => i.ToString()).Concat(Strings);

    /// <param name="publicValues">Text that identifies no tenant although a tenant holds it: the
    /// example values the API document publishes, which the gate's own valid requests use for
    /// fields with a fixed format (codes, currency, country). Left out of the values and markers.</param>
    public static async Task<VictimValues> ReadAsync(ErpTestEnvironment env, TenantSnapshot victim, Guid attacker, IReadOnlySet<string>? publicValues = null, ProductStrings? productStrings = null,
        IReadOnlySet<string>? productKeys = null)
    {
        productStrings ??= ProductStrings.FromRepository();
        publicValues ??= new HashSet<string>();
        await using var admin = await env.OpenAdminAsync();
        var strings = new List<string>();
        var classes = new Dictionary<string, string>(StringComparer.Ordinal);
        var markers = new List<string>();
        var probe = new List<string> { victim.TenantId.ToString(), victim.Code };
        probe.AddRange(victim.IdsByTable.Values.Where(ids => ids.Count > 0).Select(ids => ids[0].ToString()));
        var tables = await DbCatalog.TenantTablesAsync(admin);
        foreach (var table in tables)
        {
            foreach (var column in await DbCatalog.ColumnsAsync(admin, table))
            {
                if (column.Name == "tenant_id" || !(column.Type.StartsWith("text", StringComparison.Ordinal) ||
                                                    column.Type.StartsWith("character varying", StringComparison.Ordinal) ||
                                                    column.Type == "citext"))
                {
                    continue;
                }
                if (column.Type.EndsWith("[]", StringComparison.Ordinal))
                {
                    continue;
                }
                var name = $"\"{column.Name}\"";
                var values = await DbCatalog.ReadAsync(admin, $"""
                    SELECT DISTINCT v FROM (SELECT {name}::text AS v FROM {table.Qualified} WHERE tenant_id = @b) b
                     WHERE v IS NOT NULL AND length(v) >= 3
                       AND NOT EXISTS (SELECT 1 FROM {table.Qualified} a WHERE a.tenant_id = @a AND a.{name}::text = b.v)
                     ORDER BY v LIMIT {PerColumn}
                    """, r => r.GetString(0), ("b", victim.TenantId), ("a", attacker));
                if (values.FirstOrDefault(v => (victim.Canary is null || !string.Equals(v.Trim(), victim.Canary, StringComparison.OrdinalIgnoreCase))
                                                && !publicValues.Contains(v.Trim())) is { } first)
                {
                    probe.Add(first);
                }
                foreach (var value in values)
                {
                    if (victim.Canary is { } canary && string.Equals(value.Trim(), canary, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (publicValues.Contains(value.Trim()))
                    {
                        continue;
                    }
                    strings.Add(value);
                    classes.TryAdd(value, $"{table.Qualified}.{column.Name}");
                    if (table.Schema != "audit" && value.Length >= 16)
                    {
                        markers.Add(value);
                    }
                }
            }
        }
        strings.Add(victim.Code);

        // A marker proves a leak only if the other tenant cannot legitimately hold that text.
        // Markers are matched as substrings, so a value the other tenant holds inside one of its
        // own values (generated demo names: "Abdullah Siddiqui" here, "Abdullah Siddiqui CNRY…"
        // there) would flag the other tenant's own data as a leak. Exact duplicates are already
        // left out above; this drops markers found anywhere in the other tenant's rows.
        var otherRows = new List<string>();
        foreach (var table in tables)
        {
            otherRows.AddRange(await DbCatalog.ReadAsync(admin, $"SELECT lower(t::text) FROM {table.Qualified} t WHERE t.tenant_id = @a",
                r => r.GetString(0), ("a", attacker)));
        }
        markers = markers.Where(m => !otherRows.Any(row => row.Contains(m.ToLowerInvariant(), StringComparison.Ordinal))).ToList();

        // Nor does text the product itself ships to every tenant (a job type's Arabic name that is
        // also a seeded schedule name): the other tenant receives it whatever data it holds.
        markers = productStrings.LeaveOut(markers, out var leftOut);

        // Nor does a key the product defines for every workspace (a notification kind's code that
        // tenant B's preferences hold): read from the running app's module registrations.
        productKeys ??= env.Factory.Services.GetRequiredService<Erp.Kernel.Modules.ModuleCatalog>().ProductKeys;
        markers = LeaveOutProductKeys(markers, productKeys, out var keysLeftOut);

        return new VictimValues
        {
            Ids = victim.AllIds.ToList(),
            IdSample = victim.IdsByTable.Values.SelectMany(ids => ids.Take(5)).Append(victim.TenantId).Distinct().ToList(),
            Probe = probe.Distinct(StringComparer.Ordinal).ToList(),
            Strings = strings.Distinct(StringComparer.Ordinal).ToList(),
            StringClasses = classes,
            Markers = markers,
            ProductTextMarkersLeftOut = leftOut,
            CatalogueKeyMarkersLeftOut = keysLeftOut,
        };
    }
}
