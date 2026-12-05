using System.IO.Compression;
using System.Net.Http.Json;
using System.Text;
using Erp.Kernel.Data;
using Erp.Kernel.Security;
using Erp.Modules.ImportExport.Exports;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.ImportExport;

/// <summary>
/// Tenant-isolation attack on import and export (an import surface and an export surface): tenant B reads its own uploaded files and
/// full exports (reads only), then, signed in to tenant A, every tenant B id is tried against every import and full export action
/// (read, mapping, run, error file, discard, download), with and without tenant switch headers; tenant A uploads, checks and discards a file of its own; tenant A's lists must hold none of B's. Every byte of every answer is
/// handed back to the gate, which looks for tenant B's ids and canaries.
/// <para>
/// Then the full export itself, in this process (critic round 6, plant A2: a page of audit rows kept in a temporary file by its
/// position, not its workspace, passed every gate, because no gate had tenant B write a full export and then read tenant A's): tenant
/// B's whole export is written first, in tenant B's own unit of work, then tenant A's, in tenant A's; every file of tenant A's zip,
/// decompressed (a zip's deflated bytes hide any marker), is handed back, and the two exports must share no audit row (rows are numbered
/// by one sequence for every workspace, so a shared row is one an export did not read in its own workspace, whoever filled the kept page).
/// Tenant B's export stays in memory, is never observed, and both units of work are rolled back, so neither tenant's rows change. The export job writes the same zip with the same code
/// (<see cref="TenantExportJobHandler.WriteZipAsync"/>); only where its bytes go differs.
/// </para>
/// </summary>
internal sealed class ImportExportIsolationProbe(IServiceScopeFactory scopes) : IIsolationProbe
{
    private const string Contacts = "/api/importexport/contacts.contacts";

    public SurfaceKind Kind => SurfaceKind.Import;

    public string Name => "importexport";

    public async Task<IsolationProbeResult> RunAsync(IsolationProbeContext context, CancellationToken cancellationToken)
    {
        var observed = new List<string>();
        var failures = new List<string>();
        var attempts = 0;

        // Tenant B uses the surface on its own records right before the attack, by reading only (the gate watches tenant B's rows
        // for changes nobody of B's made): its uploaded files, their error files and its full exports.
        if (context.Victim is { } victim)
        {
            attempts++;
            using var list = await victim.GetAsync($"{Contacts}/imports?take=10", cancellationToken);
            if (!list.IsSuccessStatusCode)
            {
                failures.Add($"tenant B could not read its own imports: {(int)list.StatusCode}");
            }
            else
            {
                using var document = System.Text.Json.JsonDocument.Parse(await list.Content.ReadAsStringAsync(cancellationToken));
                foreach (var row in document.RootElement.GetProperty("items").EnumerateArray().Take(5))
                {
                    var own = row.GetProperty("id").GetGuid();
                    foreach (var path in new[] { $"{Contacts}/imports/{own}", $"{Contacts}/imports/{own}/errors" })
                    {
                        attempts++;
                        using var read = await victim.GetAsync(path, cancellationToken);
                    }
                }
            }
            attempts++;
            using var exports = await victim.GetAsync("/api/importexport/tenant-exports", cancellationToken);
        }

        foreach (var id in context.VictimIds.Append(context.VictimTenantId).Distinct())
        {
            foreach (var withHeaders in new[] { false, true })
            {
                foreach (var (method, path, body) in new (HttpMethod, string, object?)[]
                {
                    (HttpMethod.Get, $"{Contacts}/imports/{id}", null),
                    (HttpMethod.Get, $"{Contacts}/imports/{id}/errors", null),
                    (HttpMethod.Put, $"{Contacts}/imports/{id}/mapping", new { columns = new[] { new { index = 0, field = "email" } }, version = 1u }),
                    (HttpMethod.Post, $"{Contacts}/imports/{id}/run", new { dryRun = false, onError = "skip" }),
                    (HttpMethod.Delete, $"{Contacts}/imports/{id}", null),
                    (HttpMethod.Get, $"/api/importexport/tenant-exports/{id}", null),
                    (HttpMethod.Post, $"/api/importexport/tenant-exports/{id}/download", null),
                })
                {
                    using var request = new HttpRequestMessage(method, path);
                    if (body is not null)
                    {
                        request.Content = JsonContent.Create(body);
                    }
                    if (withHeaders)
                    {
                        request.Headers.TryAddWithoutValidation("X-Tenant-Id", context.VictimTenantId.ToString());
                    }
                    using var response = await context.Attacker.SendAsync(request, cancellationToken);
                    attempts++;
                    observed.Add($"{(int)response.StatusCode} {Encoding.Latin1.GetString(await response.Content.ReadAsByteArrayAsync(cancellationToken))}");
                }
            }
        }

        // A file of tenant A's own is uploaded, checked and discarded through the same endpoints, with tenant B's switch header: nothing in it
        // names tenant B (an answer repeats the file's own cells, so a cell naming tenant B's values would be read back as a leak). That tenant B's
        // organisations, references and names are found through no import lookup is judged by the contacts import tests, which use tenant B's real rows.
        var csv = "Name,Reference,Kind,Organisation,Email\r\nProbe One,PRB-1,person,No such organisation,probe1@probe.example\r\nProbe Two,PRB-2,organisation,,probe2@probe.example\r\n";
        using (var upload = new HttpRequestMessage(HttpMethod.Post, $"{Contacts}/imports") { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(csv)) })
        {
            upload.Headers.TryAddWithoutValidation("X-File-Name", "probe.csv");
            upload.Headers.TryAddWithoutValidation("X-Tenant-Id", context.VictimTenantId.ToString());
            using var response = await context.Attacker.SendAsync(upload, cancellationToken);
            attempts++;
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            observed.Add($"{(int)response.StatusCode} {text}");
            if (response.IsSuccessStatusCode)
            {
                var session = System.Text.Json.JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
                using var run = await context.Attacker.PostAsJsonAsync($"{Contacts}/imports/{session}/run", new { dryRun = true, onError = "skip" }, cancellationToken);
                attempts++;
                observed.Add($"{(int)run.StatusCode} {await run.Content.ReadAsStringAsync(cancellationToken)}");
                using var template = await context.Attacker.GetAsync($"{Contacts}/template", cancellationToken);
                attempts++;
                observed.Add($"{(int)template.StatusCode} {await template.Content.ReadAsStringAsync(cancellationToken)}");
                using var discard = await context.Attacker.DeleteAsync($"{Contacts}/imports/{session}", cancellationToken);
                attempts++;
            }
        }

        // Tenant A's own lists hold none of tenant B's files and exports.
        foreach (var path in new[] { $"{Contacts}/imports?take=30", "/api/importexport/tenant-exports" })
        {
            using var list = await context.Attacker.GetAsync(path, cancellationToken);
            attempts++;
            observed.Add($"{(int)list.StatusCode} {await list.Content.ReadAsStringAsync(cancellationToken)}");
        }

        // The full export: tenant B's first, then tenant A's, on the same process and host.
        try
        {
            using var theirs = new MemoryStream();
            await WriteExportAsync(context.VictimTenantId, theirs, cancellationToken);
            attempts++;
            using var own = new MemoryStream();
            await WriteExportAsync(context.AttackerTenantId, own, cancellationToken);
            attempts++;
            own.Position = 0;
            theirs.Position = 0;
            using var zip = new ZipArchive(own, ZipArchiveMode.Read);
            using var victimZip = new ZipArchive(theirs, ZipArchiveMode.Read);
            var files = 0;
            foreach (var entry in zip.Entries)
            {
                observed.Add($"full export of tenant A, {entry.FullName}: {await ReadAsync(entry, cancellationToken)}");
                files++;
            }
            if (files == 0 || zip.GetEntry(AuditFile) is null || victimZip.GetEntry(AuditFile) is null)
            {
                failures.Add($"tenant A's full export holds {files} files and {(zip.GetEntry(AuditFile) is null ? "no" : "an")} audit trail: the export was not judged");
            }
            else
            {
                // Audit rows are numbered by one sequence for every workspace, so the two exports can never share a row. A page kept between
                // exports (whoever wrote first, in this process or another on the host) puts the same rows in both.
                var mine = FirstColumn(await ReadAsync(zip.GetEntry(AuditFile)!, cancellationToken)).Skip(1).ToHashSet(StringComparer.Ordinal);
                var shared = FirstColumn(await ReadAsync(victimZip.GetEntry(AuditFile)!, cancellationToken)).Skip(1).Where(mine.Contains).ToList();
                if (shared.Count > 0)
                {
                    failures.Add($"tenant A's and tenant B's full exports hold {shared.Count} of the same audit rows (first ids: {string.Join(", ", shared.Take(5))}): an export carries rows it did not read in its own workspace");
                }
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            failures.Add($"the full export could not be written in the probe: {e.GetType().Name}: {e.Message}");
        }
        return new IsolationProbeResult(attempts, observed) { Failures = failures };
    }

    private const string AuditFile = "data/audit.entries.csv";

    private static async Task<string> ReadAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        using var copy = new MemoryStream();
        await using (var stream = entry.Open())
        {
            await stream.CopyToAsync(copy, cancellationToken);
        }
        return Encoding.UTF8.GetString(copy.GetBuffer(), 0, (int)copy.Length);
    }

    /// <summary>The first cell of every record of a CSV text (a quoted cell may hold commas, quotes and line breaks).</summary>
    internal static IEnumerable<string> FirstColumn(string csv)
    {
        var cell = new StringBuilder();
        var first = true;
        var quoted = false;
        for (var i = 0; i < csv.Length; i++)
        {
            var c = csv[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < csv.Length && csv[i + 1] == '"')
                {
                    if (first)
                    {
                        cell.Append('"');
                    }
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else if (first)
                {
                    cell.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                first = false;
            }
            else if (c == '\n')
            {
                yield return cell.ToString().TrimEnd('\r').TrimStart('\uFEFF');
                cell.Clear();
                first = true;
            }
            else if (first)
            {
                cell.Append(c);
            }
        }
        if (cell.Length > 0)
        {
            yield return cell.ToString();
        }
    }

    /// <summary>Writes the full export of <paramref name="tenantId"/> to <paramref name="output"/> exactly as the export job does, in a unit of
    /// work bound to that workspace as job work, and rolls the unit back (the export only reads).</summary>
    private async Task WriteExportAsync(Guid tenantId, Stream output, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<ErpDbSession>();
        await session.BeginAsync(tenantId, null, "job", cancellationToken);
        try
        {
            await TenantExportJobHandler.WriteZipAsync(scope.ServiceProvider, "csv", output, (_, _) => Task.CompletedTask, cancellationToken);
        }
        finally
        {
            await session.RollbackAsync(CancellationToken.None);
        }
    }
}
