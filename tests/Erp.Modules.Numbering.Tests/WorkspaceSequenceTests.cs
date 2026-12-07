using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Modules.Numbering.Contracts;
using Erp.Testing;
using Npgsql;

namespace Erp.Modules.Numbering.Tests;

/// <summary>
/// The sequences every company of a workspace shares (<see cref="NumberScope.Workspace"/>; the
/// platform's stand-in type <c>contacts.contact</c> until the contacts module registers its own), against
/// PostgreSQL itself on the gate seed: one counter for the whole workspace whichever company the caller
/// works in, gapless takes by many documents at once with some abandoned, a standard take in its own
/// transaction, the request's scope checked, tenant B's sequence and counter untouched, the same screen
/// and API as a company's sequence, only someone who holds the whole workspace changing it, no branch,
/// a pattern change that would repeat a number refused, the numbers given never changed, and the audit trail.
/// Tests of this class run one after another and leave the sequence as they found it where they change it.
/// </summary>
public sealed class WorkspaceSequenceTests(NumberingFixture fixture) : IClassFixture<NumberingFixture>
{
    private const string Contact = "contacts.contact";

    private ErpTestEnvironment Env => fixture.Env;

    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(4));

    private async Task<JsonElement> RowAsync(HttpClient client)
    {
        var page = await client.GetFromJsonAsync<JsonElement>("/api/numbering/sequences?take=200");
        return page.GetProperty("items").EnumerateArray().Single(r => r.GetProperty("scope").GetString() == "workspace");
    }

    private static object Body(JsonElement record, string? prefix = null, string? suffix = null, int? padding = null, string? reset = null, bool? gapless = null,
        bool perBranch = false, long? nextValue = null) => new
    {
        prefix = prefix ?? record.GetProperty("prefix").GetString(),
        suffix = suffix ?? record.GetProperty("suffix").GetString(),
        padding = padding ?? record.GetProperty("padding").GetInt32(),
        reset = reset ?? record.GetProperty("reset").GetString(),
        gapless = gapless ?? record.GetProperty("gapless").GetBoolean(),
        perBranch,
        nextValue,
        version = record.GetProperty("version").GetUInt32(),
    };

    private static async Task<HttpResponseMessage> PutAsync(HttpClient client, JsonElement record, object body) =>
        await client.PutAsJsonAsync($"/api/numbering/sequences/{record.GetProperty("id").GetGuid()}", body);

    private async Task<string> CounterFingerprintAsync(Guid tenant) => await Db.TextAsync(Env,
        "SELECT coalesce(string_agg(c.id::text || ':' || c.next_value || ':' || c.xmin::text, ',' ORDER BY c.id), '') || '|' || " +
        "(SELECT coalesce(string_agg(i.number, ',' ORDER BY i.id), '') FROM numbering.workspace_issued_numbers i WHERE i.tenant_id = @t) || '|' || " +
        "(SELECT coalesce(string_agg(s.prefix || s.suffix || s.xmin::text, ','), '') FROM numbering.workspace_sequences s WHERE s.tenant_id = @t) " +
        "FROM numbering.workspace_counters c WHERE c.tenant_id = @t", ("t", tenant));

    [Fact]
    public async Task Each_workspace_holds_one_shared_sequence_per_workspace_type_named_for_all_companies_and_the_list_shows_it_with_no_company()
    {
        Assert.Equal(1, await Db.ScalarAsync(Env, "SELECT count(*) FROM numbering.workspace_sequences WHERE tenant_id = @t AND document_type = @d", ("t", Env.TenantA.Id), ("d", Contact)));
        Assert.Equal(1, await Db.ScalarAsync(Env, "SELECT count(*) FROM numbering.workspace_sequences WHERE tenant_id = @t AND document_type = @d", ("t", Env.TenantB.Id), ("d", Contact)));
        // No company holds a sequence of a type the whole workspace numbers.
        Assert.Equal(0, await Db.ScalarAsync(Env, "SELECT count(*) FROM numbering.sequences WHERE document_type = @d", ("d", Contact)));
        Assert.Equal(("Contact · All companies", "جهة اتصال · كل الشركات"), (
            await Db.TextAsync(Env, "SELECT name_en FROM numbering.workspace_sequences WHERE tenant_id = @t", ("t", Env.TenantA.Id)),
            await Db.TextAsync(Env, "SELECT name_ar FROM numbering.workspace_sequences WHERE tenant_id = @t", ("t", Env.TenantA.Id))));

        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var row = await RowAsync(admin);
        Assert.Equal((JsonValueKind.Null, Contact, "Contact", "جهة اتصال", false, false), (row.GetProperty("companyId").ValueKind, row.GetProperty("documentType").GetString(),
            row.GetProperty("nameEn").GetString(), row.GetProperty("nameAr").GetString(), row.GetProperty("perBranch").GetBoolean(), row.GetProperty("tax").GetBoolean()));
        // The gate seed counts per month and gave tenant A's contacts 1 and 2 this month; the next is this
        // month's counter's (other tests of the class may move it on).
        var yymm = $"{Today.Year % 100:00}{Today.Month:00}";
        var next = await Db.ScalarAsync(Env, "SELECT next_value FROM numbering.workspace_counters WHERE tenant_id = @t AND period_year = @y AND period_month = @m",
            ("t", Env.TenantA.Id), ("y", Today.Year), ("m", Today.Month));
        Assert.True(next >= 3);
        Assert.Equal(($"CT-{next:000000}/{yymm}", next), (row.GetProperty("nextNumber").GetString(), row.GetProperty("nextValue").GetInt64()));
        Assert.True(row.GetProperty("canUpdate").GetBoolean());
        var filtered = (await admin.GetFromJsonAsync<JsonElement>("/api/numbering/sequences?search=contact")).GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(filtered, r => r.GetProperty("scope").GetString() == "workspace");
        // Grouped by company, the shared sequence is a group of its own with no company; filtered by a company, it is not that company's.
        var grouped = await admin.GetAsync("/api/numbering/sequences?groupBy=companyId&take=200");
        Assert.True(grouped.StatusCode == HttpStatusCode.OK, await grouped.Content.ReadAsStringAsync());
        Assert.Contains((await Json(grouped)).GetProperty("groups").EnumerateArray(), g => g.GetProperty("key").ValueKind == JsonValueKind.Null && g.GetProperty("count").GetInt64() == 1);
        var companies = await Db.CompaniesAsync(Env, Env.TenantA.Id);
        var ofCompany = (await admin.GetFromJsonAsync<JsonElement>($"/api/numbering/sequences?take=200&filter={Uri.EscapeDataString($"companyId eq '{companies[0]}'")}")).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(11, ofCompany.Count);
        Assert.DoesNotContain(ofCompany, r => r.GetProperty("scope").GetString() == "workspace");

        var record = await admin.GetFromJsonAsync<JsonElement>($"/api/numbering/sequences/{row.GetProperty("id").GetGuid()}");
        Assert.Equal(("workspace", "All companies", "كل الشركات", 0), (record.GetProperty("scope").GetString(), record.GetProperty("companyNameEn").GetString(),
            record.GetProperty("companyNameAr").GetString(), record.GetProperty("branches").GetArrayLength()));
        // The last numbers it gave, latest first, as the register holds them (the seed's among them).
        var latest = (await Db.TextAsync(Env, "SELECT string_agg(number, ',' ORDER BY created_at DESC, value DESC, id DESC) FROM (SELECT * FROM numbering.workspace_issued_numbers WHERE tenant_id = @t ORDER BY created_at DESC, value DESC, id DESC LIMIT 10) n",
            ("t", Env.TenantA.Id))).Split(',');
        Assert.Equal(latest, record.GetProperty("recent").EnumerateArray().Select(i => i.GetProperty("number").GetString()).ToArray());
        Assert.Equal(1, await Db.ScalarAsync(Env, "SELECT count(*) FROM numbering.workspace_issued_numbers WHERE tenant_id = @t AND number = @n", ("t", Env.TenantA.Id), ("n", $"CT-000002/{yymm}")));

        // Tenant B's sequence (its own prefix BCT6-) is never shown or reachable to tenant A.
        var victim = Guid.Parse(await Db.TextAsync(Env, "SELECT id::text FROM numbering.workspace_sequences WHERE tenant_id = @t", ("t", Env.TenantB.Id)));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/numbering/sequences/{victim}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"/api/numbering/sequences/{victim}",
            new { prefix = "X-", suffix = "", padding = 5, reset = "never", gapless = true, perBranch = false, version = 1 })).StatusCode);
        Assert.DoesNotContain("BCT6-", await admin.GetStringAsync("/api/numbering/sequences?take=200"), StringComparison.Ordinal);

        // A user who works in the first company only reads it (it is every company's) but may not change it.
        using var viewer = await Env.SignInAsync(Env.Email(Env.TenantA, "viewer"));
        Assert.False((await RowAsync(viewer)).GetProperty("canUpdate").GetBoolean());
    }

    [Fact]
    public async Task Users_of_different_companies_take_gapless_numbers_from_one_workspace_counter_with_no_gap_or_repeat_though_some_documents_are_abandoned()
    {
        var companies = await Db.CompaniesAsync(Env, Env.TenantA.Id);
        var user = await Db.UserAsync(Env, Env.Email(Env.TenantA, "admin"));
        var victimBefore = await CounterFingerprintAsync(Env.TenantB.Id);
        var date = new DateOnly(2033, 4, 9);
        const int documents = 24;
        var committed = new System.Collections.Concurrent.ConcurrentBag<long>();
        var abandoned = 0;
        await Task.WhenAll(Enumerable.Range(0, documents).Select(i => Task.Run(async () =>
        {
            // Half from a user of the first company only, half from a user of the second only.
            await using var unit = await Unit.UserAsync(Env, Env.TenantA.Id, user, companies[i % 2]);
            var issued = await unit.Numbers.TakeAsync(NumberRequest.ForWorkspace(Contact, date, Guid.NewGuid()), CancellationToken.None);
            Assert.True(issued.Gapless);
            Assert.Equal((NumberScope.Workspace, (Guid?)null), (issued.Scope, issued.BranchId));
            await Task.Delay(15);
            if (i % 4 == 0)
            {
                await unit.RollbackAsync();
                Interlocked.Increment(ref abandoned);
            }
            else
            {
                await unit.CommitAsync();
                committed.Add(issued.Value);
            }
        })));
        // The gate seed's pattern counts per month: April 2033 starts at 1.
        Assert.Equal(Enumerable.Range(1, documents - abandoned).Select(v => (long)v), committed.Order());
        Assert.Equal(documents - abandoned, await Db.ScalarAsync(Env,
            "SELECT count(*) FROM numbering.workspace_issued_numbers WHERE tenant_id = @t AND document_type = @d AND document_date = @date", ("t", Env.TenantA.Id), ("d", Contact), ("date", date)));
        Assert.Equal(1, await Db.ScalarAsync(Env, "SELECT count(*) FROM numbering.workspace_issued_numbers WHERE tenant_id = @t AND number = @n",
            ("t", Env.TenantA.Id), ("n", $"CT-{documents - abandoned:000000}/3304")));
        // Tenant B's counter and numbers did not move.
        Assert.Equal(victimBefore, await CounterFingerprintAsync(Env.TenantB.Id));
        // The preview is the number the next take gets.
        await using var job = await Unit.JobAsync(Env, Env.TenantA.Id);
        var preview = await job.Numbers.PreviewAsync(NumberRequest.ForWorkspace(Contact, date), CancellationToken.None);
        Assert.Equal(($"CT-{documents - abandoned + 1:000000}/3304", NumberScope.Workspace), (preview.Number, preview.Scope));
        Assert.Equal(preview.Number, (await job.Numbers.TakeAsync(NumberRequest.ForWorkspace(Contact, date), CancellationToken.None)).Number);
        await job.RollbackAsync();
    }

    [Fact]
    public async Task A_workspace_number_is_asked_for_with_no_company_and_a_company_number_with_one_and_both_tenants_count_apart()
    {
        var companies = await Db.CompaniesAsync(Env, Env.TenantA.Id);
        var victims = await Db.CompaniesAsync(Env, Env.TenantB.Id);
        var date = new DateOnly(2034, 2, 2);
        await using (var unit = await Unit.JobAsync(Env, Env.TenantA.Id))
        {
            foreach (var request in new[]
            {
                new NumberRequest(Contact, companies[0], date),
                new NumberRequest(Contact, victims[0], date),
                NumberRequest.ForWorkspace(Contact, date) with { BranchId = Guid.NewGuid() },
                NumberRequest.ForWorkspace("purchasing.order", date),
            })
            {
                var refused = await Assert.ThrowsAsync<NumberingException>(() => unit.Numbers.TakeAsync(request, CancellationToken.None));
                Assert.Equal(NumberingException.ScopeMismatch, refused.Code);
                Assert.Equal(NumberingException.ScopeMismatch, (await Assert.ThrowsAsync<NumberingException>(() => unit.Numbers.PreviewAsync(request, CancellationToken.None))).Code);
            }
            Assert.Equal(NumberingException.DateOutOfRange, (await Assert.ThrowsAsync<NumberingException>(() =>
                unit.Numbers.TakeAsync(NumberRequest.ForWorkspace(Contact, new DateOnly(2300, 1, 1)), CancellationToken.None))).Code);
            await unit.RollbackAsync();
        }
        // Each workspace counts its own: tenant A and tenant B both start the month at 1, in their own patterns.
        await using (var a = await Unit.JobAsync(Env, Env.TenantA.Id))
        {
            Assert.Equal("CT-000001/3402", (await a.Numbers.TakeAsync(NumberRequest.ForWorkspace(Contact, date), CancellationToken.None)).Number);
            await a.CommitAsync();
        }
        await using (var b = await Unit.JobAsync(Env, Env.TenantB.Id))
        {
            Assert.Equal("BCT6-0000001/3402", (await b.Numbers.TakeAsync(NumberRequest.ForWorkspace(Contact, date), CancellationToken.None)).Number);
            await b.RollbackAsync();
        }
    }

    [Fact]
    public async Task A_standard_workspace_sequence_gives_its_number_in_a_transaction_of_its_own_and_a_failed_document_leaves_a_gap()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        var row = await RowAsync(admin);
        // May skip numbers from now on, and the next number of this month moved on by hand (recorded on the sequence).
        var current = row.GetProperty("nextValue").GetInt64();
        var standard = await PutAsync(admin, row, Body(row, gapless: false, nextValue: current + 10));
        Assert.True(standard.StatusCode == HttpStatusCode.OK, await standard.Content.ReadAsStringAsync());
        Assert.Equal(current + 10, (await Json(standard)).GetProperty("nextValue").GetInt64());
        Assert.Equal($"{current}:{current + 10}", await Db.TextAsync(Env, "SELECT next_set_from || ':' || next_set_to FROM numbering.workspace_sequences WHERE tenant_id = @t", ("t", Env.TenantA.Id)));
        try
        {
            var date = new DateOnly(2035, 7, 7);
            await using (var held = await Unit.JobAsync(Env, Env.TenantA.Id))
            {
                var first = await held.Numbers.TakeAsync(NumberRequest.ForWorkspace(Contact, date), CancellationToken.None);
                Assert.False(first.Gapless);
                // Another document does not wait for this one, and this one's failure leaves its number used.
                await using var other = await Unit.JobAsync(Env, Env.TenantA.Id);
                Assert.Equal(first.Value + 1, (await other.Numbers.TakeAsync(NumberRequest.ForWorkspace(Contact, date), CancellationToken.None)).Value);
                await other.CommitAsync();
                await held.RollbackAsync();
            }
            Assert.Equal(2, await Db.ScalarAsync(Env, "SELECT count(*) FROM numbering.workspace_issued_numbers WHERE tenant_id = @t AND document_date = @d",
                ("t", Env.TenantA.Id), ("d", date)));
        }
        finally
        {
            var now = await RowAsync(admin);
            Assert.Equal(HttpStatusCode.OK, (await PutAsync(admin, now, Body(now, gapless: true))).StatusCode);
        }
    }

    [Fact]
    public async Task Only_someone_who_holds_the_whole_workspace_changes_a_shared_sequence_which_has_no_branch_and_never_repeats_a_number()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var arabic = await Env.SignInAsync(Env.Email(Env.TenantA, "admin.ar"));
        using var viewer = await Env.SignInAsync(Env.Email(Env.TenantA, "viewer"));
        var row = await RowAsync(admin);
        var original = (row.GetProperty("prefix").GetString()!, row.GetProperty("suffix").GetString()!);
        Assert.Equal(HttpStatusCode.Forbidden, (await PutAsync(viewer, row, Body(row, prefix: "VW-"))).StatusCode);

        // The Arabic administrator works in one branch of the second company only: refused, in Arabic, nothing written.
        var before = await Db.TextAsync(Env, "SELECT prefix || ':' || xmin::text FROM numbering.workspace_sequences WHERE tenant_id = @t", ("t", Env.TenantA.Id));
        Assert.False((await RowAsync(arabic)).GetProperty("canUpdate").GetBoolean());
        var limited = await PutAsync(arabic, row, Body(row, prefix: "LIM-"));
        Assert.Equal(HttpStatusCode.Forbidden, limited.StatusCode);
        var problem = await Json(limited);
        Assert.Equal("numbering.workspaceNeedsEveryCompany", problem.GetProperty("code").GetString());
        Assert.Matches(@"\p{IsArabic}", problem.GetProperty("title").GetString()!);
        Assert.Equal(before, await Db.TextAsync(Env, "SELECT prefix || ':' || xmin::text FROM numbering.workspace_sequences WHERE tenant_id = @t", ("t", Env.TenantA.Id)));

        // No branch: neither the token nor counting per branch, named on the field that holds it.
        var branch = await PutAsync(admin, row, Body(row, prefix: "CT-{BRANCH}-"));
        Assert.Equal(HttpStatusCode.BadRequest, branch.StatusCode);
        Assert.Equal("numberingWorkspaceNoBranch", (await Json(branch)).GetProperty("errors").GetProperty("prefix")[0].GetProperty("code").GetString());
        var perBranch = await PutAsync(admin, row, Body(row, perBranch: true));
        Assert.Equal("numberingWorkspaceNoBranch", (await Json(perBranch)).GetProperty("errors").GetProperty("perBranch")[0].GetProperty("code").GetString());

        // Counting per year from now on would start May 2038's year again at 1 and give CT-000001/3805 a
        // second time: refused, with the number in the reason.
        await using (var unit = await Unit.JobAsync(Env, Env.TenantA.Id))
        {
            await unit.Numbers.TakeAsync(NumberRequest.ForWorkspace(Contact, new DateOnly(2038, 5, 5)), CancellationToken.None);
            await unit.Numbers.TakeAsync(NumberRequest.ForWorkspace(Contact, new DateOnly(2038, 5, 6)), CancellationToken.None);
            await unit.CommitAsync();
        }
        var repeat = await PutAsync(admin, row, Body(row, reset: "yearly"));
        Assert.Equal(HttpStatusCode.BadRequest, repeat.StatusCode);
        var repeated = (await Json(repeat)).GetProperty("errors").GetProperty("prefix")[0];
        Assert.Equal("numberingPatternRepeatsNumber", repeated.GetProperty("code").GetString());
        Assert.Contains("/3805", repeated.GetProperty("message").GetString(), StringComparison.Ordinal);

        // A valid change, with its version, is saved and in the audit trail with who made it.
        var changed = await PutAsync(admin, row, Body(row, prefix: "CUS-", padding: 5));
        Assert.True(changed.StatusCode == HttpStatusCode.OK, await changed.Content.ReadAsStringAsync());
        var saved = await Json(changed);
        Assert.StartsWith("CUS-", saved.GetProperty("nextNumber").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, (await PutAsync(admin, row, Body(row, prefix: "OLD-"))).StatusCode);
        Assert.Equal(1, await Db.ScalarAsync(Env,
            "SELECT count(*) FROM audit.entries WHERE tenant_id = @t AND table_schema = 'numbering' AND table_name = 'workspace_sequences' AND action = 'update' AND changes::text LIKE '%CUS-%' AND actor_id IS NOT NULL",
            ("t", Env.TenantA.Id)));
        // Numbers of this month were given and the sequence never skips: the next number neither moves on nor back.
        Assert.Equal("numberingGaplessNextNumberFixed", (await Json(await PutAsync(admin, saved, Body(saved, nextValue: 9000))))
            .GetProperty("errors").GetProperty("nextValue")[0].GetProperty("code").GetString());
        Assert.Equal("numberingNextNumberBelowIssued", (await Json(await PutAsync(admin, saved, Body(saved, nextValue: 1))))
            .GetProperty("errors").GetProperty("nextValue")[0].GetProperty("code").GetString());
        var back = await PutAsync(admin, saved, Body(saved, prefix: original.Item1, suffix: original.Item2, padding: 6));
        Assert.True(back.StatusCode == HttpStatusCode.OK, await back.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_number_a_shared_sequence_gave_is_never_changed_or_removed_and_each_take_is_in_the_audit_trail()
    {
        var date = new DateOnly(2037, 11, 11);
        var source = Guid.NewGuid();
        await using (var unit = await Unit.JobAsync(Env, Env.TenantA.Id))
        {
            Assert.Equal("CT-000001/3711", (await unit.Numbers.TakeAsync(NumberRequest.ForWorkspace(Contact, date, source), CancellationToken.None)).Number);
            await unit.CommitAsync();
        }
        Assert.Equal(1, await Db.ScalarAsync(Env,
            "SELECT count(*) FROM audit.entries WHERE tenant_id = @t AND table_schema = 'numbering' AND table_name = 'workspace_issued_numbers' AND action = 'insert' AND changes::text LIKE @s",
            ("t", Env.TenantA.Id), ("s", $"%{source}%")));
        Assert.Equal("CT-000001/3711", await Db.TextAsync(Env, "SELECT code FROM numbering.workspace_issued_numbers WHERE source_id = @s", ("s", source)));
        Assert.Equal("Contact · All companies", await Db.TextAsync(Env,
            "SELECT c.name_en FROM numbering.workspace_counters c WHERE c.tenant_id = @t AND c.period_year = 2037 AND c.period_month = 11", ("t", Env.TenantA.Id)));
        // As the application role: the given number cannot be changed or removed (the privilege is revoked).
        foreach (var statement in new[] { "UPDATE numbering.workspace_issued_numbers SET number = 'X' WHERE source_id = @s", "DELETE FROM numbering.workspace_issued_numbers WHERE source_id = @s" })
        {
            await using var app = await Env.OpenAppAsync();
            await using var tx = await app.BeginTransactionAsync();
            await using var command = new NpgsqlCommand(statement, app, tx);
            command.Parameters.AddWithValue("s", source);
            var denied = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }
    }
}
