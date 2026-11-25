using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Gates.Tests.Infrastructure;
using Erp.Testing;

namespace Erp.Gates.Tests.G2;

/// <summary>
/// G2, what the approvals permissions let a request write. The generic write-set gate (<see cref="WriteSets"/>) reaches the demo purchase
/// request's own endpoints, but a rule needs real approvers, a stand-in a real colleague, and a submission, an approval, a rejection or a recall a
/// request that waits for exactly the person who decides, none of which a generated body can name; those endpoints are listed in
/// tests/Gates/write-set-unexercised.txt. This gate sends them itself, each as a user holding exactly the endpoint's permission (and what
/// the handler also asks for), and reads from the audit trail every row each request changed: nothing outside the permission's write set
/// (tests/Gates/permission-write-sets.txt) may change. A user holding the read permissions only must be refused with nothing written.
/// </summary>
public sealed class ApprovalsWriteSetTests(ApprovalsWriteSetFixture fixture) : IClassFixture<ApprovalsWriteSetFixture>
{
    private ErpTestEnvironment Env => fixture.Env;

    private sealed record Allowed(string Table, string Action, string[]? Columns = null);

    private static readonly Allowed[] RuleCreate = [new("approvals.rules", "insert"), new("approvals.rule_steps", "insert"), new("approvals.rule_approvers", "insert")];

    private static readonly Allowed[] RuleUpdate =
    [
        new("approvals.rules", "update", ["name", "record_type", "is_enabled", "priority", "condition_kind", "threshold_value", "threshold_currency", "note"]),
        new("approvals.rule_steps", "insert"), new("approvals.rule_steps", "delete"), new("approvals.rule_approvers", "insert"), new("approvals.rule_approvers", "delete"),
    ];

    private static readonly Allowed[] Submit =
    [
        new("approvals.requests", "insert"), new("approvals.request_steps", "insert"), new("approvals.request_tasks", "insert"), new("approvals.request_events", "insert"),
        new("approvals.requests", "update", ["status", "decided_at", "current_position"]), new("approvals.request_steps", "update", ["status"]), new("approvals.request_tasks", "update", ["status"]),
        new("approvals.demo_requests", "update", ["status"]), new("notifications.notifications", "insert"), new("notifications.mails", "insert"),
    ];

    private static readonly Allowed[] Decide =
    [
        new("approvals.requests", "update", ["status", "decided_at", "current_position", "decision_comment"]), new("approvals.request_steps", "update", ["status"]),
        new("approvals.request_tasks", "insert"), new("approvals.request_tasks", "update", ["status", "decided_at", "decided_by", "comment"]), new("approvals.request_events", "insert"),
        new("approvals.demo_requests", "update", ["status"]), new("notifications.notifications", "insert"), new("notifications.mails", "insert"),
    ];

    private static readonly Allowed[] Delegate =
    [
        new("approvals.delegations", "insert"), new("approvals.delegations", "update", ["to_user_id", "starts_on", "ends_on", "is_enabled", "note"]),
    ];

    private static string[] Judge(IEnumerable<(string Table, string Action, Guid? Record, string[] Columns)> writes, Allowed[] allowed, string permission) =>
        [.. writes.Where(w => !allowed.Any(a => a.Table == w.Table && a.Action == w.Action && (a.Columns is null || w.Action != "update" || w.Columns.All(c => a.Columns.Contains(c)))))
            .Select(w => $"wrote {w.Action} {w.Table} {w.Record} ({string.Join(", ", w.Columns)}) outside the write set of {permission}")];

    private async Task<(Guid Id, string Version)> NewDemoAsync(HttpClient client, decimal amount)
    {
        using var made = await client.PostAsJsonAsync("/api/approvals/demo", new { title = $"aws {Guid.NewGuid():N}"[..14], amount, currency = "AED" });
        var text = await made.Content.ReadAsStringAsync();
        Assert.True(made.StatusCode == HttpStatusCode.Created, text);
        var json = JsonDocument.Parse(text).RootElement;
        return (json.GetProperty("id").GetGuid(), json.GetProperty("version").GetRawText());
    }

    [Fact]
    public async Task Rules_are_written_with_their_steps_and_approvers_and_nothing_else()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var author = await UserHoldingAsync(admin, "aws.author", ["approvals.rules.create", "approvals.rules.update", "approvals.rules.read"]);
        using var reader = await UserHoldingAsync(admin, "aws.rulereader", ["approvals.rules.read"]);
        var approver = await UserIdAsync(admin, Env.Email(Env.TenantA, "admin"));
        var steps = new[] { new { stepName = "One", mode = "any", approvers = new[] { new { kind = "user", id = approver } } } };

        var before = await LastAuditIdAsync();
        using var made = await author.PostAsJsonAsync("/api/approvals/rules", new { ruleName = $"aws rule {Guid.NewGuid():N}"[..20], recordType = "approvals.demo_requests", conditionKind = "amountAtLeast", thresholdValue = 88000m, priority = 900, steps });
        var text = await made.Content.ReadAsStringAsync();
        Assert.True(made.StatusCode == HttpStatusCode.Created, text);
        var rule = JsonDocument.Parse(text).RootElement;
        var problems = Judge(await WritesSinceAsync(before), RuleCreate, "approvals.rules.create");
        Assert.True(problems.Length == 0, string.Join("\n", problems));

        before = await LastAuditIdAsync();
        using var changed = await author.PutAsJsonAsync($"/api/approvals/rules/{rule.GetProperty("id").GetGuid()}", new
        {
            ruleName = rule.GetProperty("ruleName").GetString(), recordType = "approvals.demo_requests", isEnabled = false, priority = 901, conditionKind = "amountAbove", thresholdValue = 89000m,
            note = "changed", steps = new[] { new { stepName = "Two", mode = "all", approvers = new[] { new { kind = "user", id = approver } } } }, version = rule.GetProperty("version").GetUInt32(),
        });
        Assert.True(changed.StatusCode == HttpStatusCode.OK, await changed.Content.ReadAsStringAsync());
        problems = Judge(await WritesSinceAsync(before), RuleUpdate, "approvals.rules.update");
        Assert.True(problems.Length == 0, string.Join("\n", problems));

        before = await LastAuditIdAsync();
        using var refused = await reader.PostAsJsonAsync("/api/approvals/rules", new { ruleName = "x", recordType = "approvals.demo_requests", conditionKind = "always", steps });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        using var refusedPut = await reader.PutAsJsonAsync($"/api/approvals/rules/{rule.GetProperty("id").GetGuid()}", new { });
        Assert.Equal(HttpStatusCode.Forbidden, refusedPut.StatusCode);
        Assert.DoesNotContain(await WritesSinceAsync(before), w => w.Table.StartsWith("approvals.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_stand_in_is_given_by_the_caller_only_and_writes_nothing_else()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var giver = await UserHoldingAsync(admin, "aws.giver", ["approvals.delegations.manage", "approvals.delegations.read"]);
        using var reader = await UserHoldingAsync(admin, "aws.delegationreader", ["approvals.delegations.read"]);
        var colleague = await UserIdAsync(admin, Env.Email(Env.TenantA, "admin"));
        var colleagueEmail = Env.Email(Env.TenantA, "admin");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var before = await LastAuditIdAsync();
        using var made = await giver.PostAsJsonAsync("/api/approvals/delegations", new { @delegate = new { id = colleague }, startsOn = today, endsOn = today.AddDays(3), isEnabled = true, note = "aws", fromUser = colleague });
        var text = await made.Content.ReadAsStringAsync();
        Assert.True(made.StatusCode == HttpStatusCode.Created, text);
        var row = JsonDocument.Parse(text).RootElement;
        // Whatever the body names, the stand-in is from the caller.
        Assert.NotEqual(colleague, row.GetProperty("fromUser").GetGuid());
        var problems = Judge(await WritesSinceAsync(before), Delegate, "approvals.delegations.manage");
        Assert.True(problems.Length == 0, string.Join("\n", problems));
        before = await LastAuditIdAsync();
        using var off = await giver.PutAsJsonAsync($"/api/approvals/delegations/{row.GetProperty("id").GetGuid()}", new { @delegate = new { id = colleague }, startsOn = today, endsOn = today.AddDays(3), isEnabled = false, note = "aws off", version = row.GetProperty("version").GetUInt32() });
        Assert.True(off.StatusCode == HttpStatusCode.OK, await off.Content.ReadAsStringAsync());
        problems = Judge(await WritesSinceAsync(before), Delegate, "approvals.delegations.manage");
        Assert.True(problems.Length == 0, string.Join("\n", problems));
        before = await LastAuditIdAsync();
        using var refused = await reader.PostAsJsonAsync("/api/approvals/delegations", new { @delegate = new { id = colleague }, startsOn = today, endsOn = today, isEnabled = true });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.DoesNotContain(await WritesSinceAsync(before), w => w.Table.StartsWith("approvals.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Submitting_deciding_and_calling_back_write_only_what_their_permissions_cover()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var sender = await UserHoldingAsync(admin, "aws.sender", ["approvals.requests.submit", "approvals.demo.update", "approvals.demo.create", "approvals.demo.read", "approvals.requests.read"]);
        using var decider = await UserHoldingAsync(admin, "aws.decider", ["approvals.requests.decide", "approvals.inbox.read"]);
        using var reader = await UserHoldingAsync(admin, "aws.requestreader", ["approvals.requests.read", "approvals.inbox.read", "approvals.demo.read"]);
        var deciderId = await UserIdAsync(admin, Env.Email(Env.TenantA, "aws.decider"));
        // From AED 66,000 only the decider is asked, in one step.
        using var rule = await admin.PostAsJsonAsync("/api/approvals/rules", new
        {
            ruleName = $"aws decide {Guid.NewGuid():N}"[..20], recordType = "approvals.demo_requests", conditionKind = "amountAtLeast", thresholdValue = 66000m, priority = 1,
            steps = new[] { new { stepName = "Decider", mode = "any", approvers = new[] { new { kind = "user", id = deciderId } } } },
        });
        Assert.True(rule.StatusCode == HttpStatusCode.Created, await rule.Content.ReadAsStringAsync());

        var (approvedDemo, _) = await NewDemoAsync(sender, 66500m);
        var (rejectedDemo, _) = await NewDemoAsync(sender, 66600m);
        var (recalledDemo, _) = await NewDemoAsync(sender, 66700m);
        var (lockedDemo, _) = await NewDemoAsync(sender, 66800m);

        async Task<Guid> SendAsync(Guid demo)
        {
            var before = await LastAuditIdAsync();
            using var made = await sender.PostAsJsonAsync("/api/approvals/requests", new { recordType = "approvals.demo_requests", recordId = demo, comment = "aws" });
            var text = await made.Content.ReadAsStringAsync();
            Assert.True(made.StatusCode == HttpStatusCode.Created, text);
            var problems = Judge(await WritesSinceAsync(before), Submit, "approvals.requests.submit");
            Assert.True(problems.Length == 0, string.Join("\n", problems));
            return JsonDocument.Parse(text).RootElement.GetProperty("id").GetGuid();
        }

        var approveId = await SendAsync(approvedDemo);
        var rejectId = await SendAsync(rejectedDemo);
        var recallId = await SendAsync(recalledDemo);
        var lockedId = await SendAsync(lockedDemo);

        var before = await LastAuditIdAsync();
        using var approved = await decider.PostAsJsonAsync($"/api/approvals/requests/{approveId}/approve", new { comment = "aws" });
        Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        var problemsApprove = Judge(await WritesSinceAsync(before), Decide, "approvals.requests.decide");
        Assert.True(problemsApprove.Length == 0, string.Join("\n", problemsApprove));

        before = await LastAuditIdAsync();
        using var rejected = await decider.PostAsJsonAsync($"/api/approvals/requests/{rejectId}/reject", new { comment = "aws no" });
        Assert.True(rejected.StatusCode == HttpStatusCode.OK, await rejected.Content.ReadAsStringAsync());
        var problemsReject = Judge(await WritesSinceAsync(before), Decide, "approvals.requests.decide");
        Assert.True(problemsReject.Length == 0, string.Join("\n", problemsReject));

        before = await LastAuditIdAsync();
        using var recalled = await sender.PostAsJsonAsync($"/api/approvals/requests/{recallId}/recall", new { comment = "aws back" });
        Assert.True(recalled.StatusCode == HttpStatusCode.OK, await recalled.Content.ReadAsStringAsync());
        var problemsRecall = Judge(await WritesSinceAsync(before), Submit, "approvals.requests.submit");
        Assert.True(problemsRecall.Length == 0, string.Join("\n", problemsRecall));

        // Refusals write nothing: the sender may not decide, the decider may not recall or send, a reader neither.
        before = await LastAuditIdAsync();
        foreach (var (client, path) in new[]
                 {
                     (sender, $"/api/approvals/requests/{lockedId}/approve"), (sender, $"/api/approvals/requests/{lockedId}/reject"), (reader, $"/api/approvals/requests/{lockedId}/approve"),
                     (decider, $"/api/approvals/requests/{lockedId}/recall"), (reader, $"/api/approvals/requests/{lockedId}/recall"),
                 })
        {
            using var refused = await client.PostAsJsonAsync(path, new { comment = "no" });
            Assert.True(refused.StatusCode == HttpStatusCode.Forbidden, $"{path}: {(int)refused.StatusCode} {await refused.Content.ReadAsStringAsync()}");
        }
        using var readerSend = await reader.PostAsJsonAsync("/api/approvals/requests", new { recordType = "approvals.demo_requests", recordId = lockedDemo });
        Assert.Equal(HttpStatusCode.Forbidden, readerSend.StatusCode);
        using var deciderSend = await decider.PostAsJsonAsync("/api/approvals/requests", new { recordType = "approvals.demo_requests", recordId = lockedDemo });
        Assert.Equal(HttpStatusCode.Forbidden, deciderSend.StatusCode);
        // A sender without the permission that changes records of the kind is refused even holding the submit permission.
        using var onlySubmit = await UserHoldingAsync(admin, "aws.onlysubmit", ["approvals.requests.submit", "approvals.demo.read"]);
        using var refusedKind = await onlySubmit.PostAsJsonAsync("/api/approvals/requests", new { recordType = "approvals.demo_requests", recordId = lockedDemo });
        Assert.Equal(HttpStatusCode.Forbidden, refusedKind.StatusCode);
        Assert.DoesNotContain(await WritesSinceAsync(before), w => w.Table.StartsWith("approvals.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Choosing_notifications_writes_only_the_callers_own_preference_rows()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var chooser = await UserHoldingAsync(admin, "aws.chooser", ["notifications.preferences.update", "notifications.preferences.read"]);
        using var reader = await UserHoldingAsync(admin, "aws.prefreader", ["notifications.preferences.read"]);
        var before = await LastAuditIdAsync();
        using var made = await chooser.PutAsJsonAsync("/api/notifications/preferences", new { preferences = new[] { new { kind = "approvals.requested", inApp = false, email = true } } });
        Assert.True(made.StatusCode == HttpStatusCode.OK, await made.Content.ReadAsStringAsync());
        var writes = await WritesSinceAsync(before);
        Assert.NotEmpty(writes);
        var problems = Judge(writes, [new Allowed("notifications.preferences", "insert"), new Allowed("notifications.preferences", "update", ["in_app", "email"])], "notifications.preferences.update");
        Assert.True(problems.Length == 0, string.Join("\n", problems));
        before = await LastAuditIdAsync();
        using var refused = await reader.PutAsJsonAsync("/api/notifications/preferences", new { preferences = new[] { new { kind = "approvals.requested", inApp = true, email = true } } });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Empty(await WritesSinceAsync(before));
    }

    private async Task<Guid> UserIdAsync(HttpClient admin, string email)
    {
        var page = await admin.GetFromJsonAsync<JsonElement>("/api/identity/users?take=5&search=" + Uri.EscapeDataString(email));
        return page.GetProperty("items").EnumerateArray().First(u => string.Equals(u.GetProperty("email").GetString(), email, StringComparison.OrdinalIgnoreCase)).GetProperty("id").GetGuid();
    }

    private async Task<HttpClient> UserHoldingAsync(HttpClient admin, string local, string[] permissions)
    {
        using var role = await admin.PostAsJsonAsync("/api/identity/roles", new { nameEn = $"Role {local}", nameAr = $"دور {local}", permissions });
        Assert.True(role.StatusCode == HttpStatusCode.Created, await role.Content.ReadAsStringAsync());
        var roleId = (await role.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var user = await admin.PostAsJsonAsync("/api/identity/users", new
        {
            email = $"{local}@{Env.TenantA.EmailDomain}", displayName = local, language = "en", password = ErpTestEnvironment.Password, mustChangePassword = false,
            roleIds = new[] { roleId },
        });
        Assert.True(user.StatusCode == HttpStatusCode.Created, await user.Content.ReadAsStringAsync());
        var userId = (await user.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var access = await admin.GetFromJsonAsync<JsonElement>($"/api/tenancy/access/{userId}");
        var given = access.GetProperty("options").EnumerateArray()
            .Select(o => new { companyId = o.GetProperty("id").GetGuid(), allBranches = true, branchIds = Array.Empty<Guid>() }).ToList();
        using var put = await admin.PutAsJsonAsync($"/api/tenancy/access/{userId}", new { companies = given, version = access.GetProperty("version").GetUInt32() });
        Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
        return await Env.SignInAsync($"{local}@{Env.TenantA.EmailDomain}");
    }

    private async Task<long> LastAuditIdAsync()
    {
        await using var owner = await Env.OpenAdminAsync();
        return await DbCatalog.ScalarAsync<long>(owner, "SELECT COALESCE(max(id), 0) FROM audit.entries");
    }

    private async Task<List<(string Table, string Action, Guid? Record, string[] Columns)>> WritesSinceAsync(long after)
    {
        await using var owner = await Env.OpenAdminAsync();
        return await DbCatalog.ReadAsync(owner,
            "SELECT table_schema || '.' || table_name, action, record_id, ARRAY(SELECT jsonb_object_keys(changes) ORDER BY 1) FROM audit.entries WHERE id > @after ORDER BY id",
            r => (r.GetString(0), r.GetString(1), r.IsDBNull(2) ? (Guid?)null : r.GetGuid(2), r.GetFieldValue<string[]>(3)), ("after", after));
    }
}

/// <summary>Its own environment: the gate writes rules, stand-ins and requests of tenant A.</summary>
public sealed class ApprovalsWriteSetFixture : IAsyncLifetime
{
    public ErpTestEnvironment Env { get; private set; } = null!;

    public async ValueTask InitializeAsync() => Env = await ErpTestEnvironment.StartGateAsync();

    public async ValueTask DisposeAsync() => await Env.DisposeAsync();
}
