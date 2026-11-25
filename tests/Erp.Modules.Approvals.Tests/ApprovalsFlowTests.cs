using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Testing;
using static Erp.Modules.Approvals.Tests.ApprovalsFixture;

namespace Erp.Modules.Approvals.Tests;

/// <summary>
/// Submit, approve, reject and recall on the demo purchase request: the rule that applies (AED 5,000 or more), the lock a waiting
/// record is under, steps in sequence and in parallel, the inbox, the people asked and their stand-ins, the history and
/// the notifications each decision sends.
/// </summary>
[Collection(ApprovalsCollection.Name)]
public sealed class ApprovalsFlowTests(ApprovalsFixture fixture)
{
    private ErpTestEnvironment Env => fixture.Env;

    private static async Task<Guid> RuleAsync(HttpClient admin, string name, int priority, string kind, decimal? threshold, object[] steps)
    {
        var created = await Ok(await admin.PostAsJsonAsync("/api/approvals/rules", new
        {
            ruleName = name, recordType = "approvals.demo_requests", isEnabled = true, priority, conditionKind = kind, thresholdValue = threshold, steps,
        }), HttpStatusCode.Created);
        return created.GetProperty("id").GetGuid();
    }

    /// <summary>Another administrator, so a step can hold two people who are neither the submitter nor each other.</summary>
    private async Task<(Guid Id, HttpClient Client)> ThirdAdministratorAsync(string local)
    {
        using var admin = await fixture.MariamAsync();
        var roles = await Rows(admin, "/api/identity/roles?take=50");
        var administrator = roles.First(r => r.GetProperty("nameEn").GetString() == "Administrator").GetProperty("id").GetGuid();
        var email = Env.Email(Env.TenantA, local);
        var created = await Ok(await admin.PostAsJsonAsync("/api/identity/users", new { email, displayName = "Third " + local, language = "en", password = ErpTestEnvironment.Password, mustChangePassword = false, roleIds = new[] { administrator } }), HttpStatusCode.Created);
        return (created.GetProperty("id").GetGuid(), await Env.SignInAsync(email));
    }

    private static async Task<Guid> UserIdAsync(HttpClient client, string email)
    {
        var rows = await Rows(client, "/api/identity/users?take=5&search=" + Uri.EscapeDataString(email));
        return rows.First(r => string.Equals(r.GetProperty("email").GetString(), email, StringComparison.OrdinalIgnoreCase)).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task A_request_below_every_rule_is_approved_at_once_and_says_why()
    {
        using var fatima = await fixture.FatimaAsync();
        var demo = await NewDemoAsync(fatima, 1200m, "Small order");
        var request = await SubmitAsync(fatima, demo);
        Assert.Equal("approved", request.GetProperty("status").GetString());
        Assert.Contains(request.GetProperty("events").EnumerateArray(), e => e.GetProperty("kind").GetString() == "autoApproved");
        Assert.Equal("approved", (await DemoAsync(fatima, demo)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_request_over_the_limit_locks_the_record_waits_in_the_approvers_inbox_and_is_approved_by_them()
    {
        using var fatima = await fixture.FatimaAsync();
        using var mariam = await fixture.MariamAsync();
        var demo = await NewDemoAsync(fatima, 7500m, "Office chairs for the new floor");
        var request = await SubmitAsync(fatima, demo, "Needed by the end of the month");
        var id = request.GetProperty("id").GetGuid();
        Assert.Equal("pending", request.GetProperty("status").GetString());
        Assert.Equal("Needed by the end of the month", request.GetProperty("submitComment").GetString());
        Assert.False(request.GetProperty("canDecide").GetBoolean());
        Assert.True(request.GetProperty("canRecall").GetBoolean());

        // The record is locked: no change, no delete, no second request.
        var edit = await fatima.PutAsJsonAsync($"/api/approvals/demo/{demo}", new { title = "Changed", amount = 100m, currency = "AED", version = (await DemoAsync(fatima, demo)).GetProperty("version").GetUInt32() });
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);
        Assert.Equal("approvals.locked", await ProblemCodeAsync(edit));
        Assert.Equal(HttpStatusCode.Conflict, (await fatima.DeleteAsync($"/api/approvals/demo/{demo}")).StatusCode);
        var again = await fatima.PostAsJsonAsync("/api/approvals/requests", new { recordType = "approvals.demo_requests", recordId = demo });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        // It waits in Mariam's inbox, not in the submitter's own (nobody approves their own request).
        Assert.Contains(await Rows(mariam, "/api/approvals/inbox?take=100"), r => r.GetProperty("id").GetGuid() == id);
        Assert.DoesNotContain(await Rows(fatima, "/api/approvals/inbox?take=100"), r => r.GetProperty("id").GetGuid() == id);
        Assert.Equal(HttpStatusCode.NotFound, (await fatima.GetAsync($"/api/approvals/inbox/{id}")).StatusCode);
        var opened = await Ok(await mariam.GetAsync($"/api/approvals/inbox/{id}"));
        Assert.True(opened.GetProperty("canDecide").GetBoolean());

        // The submitter cannot approve it; the approver can, and the record is released as approved.
        Assert.Equal(HttpStatusCode.Forbidden, (await fatima.PostAsJsonAsync($"/api/approvals/requests/{id}/approve", new { })).StatusCode);
        var approved = await Ok(await mariam.PostAsJsonAsync($"/api/approvals/requests/{id}/approve", new { comment = "Fine." }));
        Assert.Equal("approved", approved.GetProperty("status").GetString());
        Assert.False(approved.GetProperty("canDecide").GetBoolean());
        Assert.Equal("approved", (await DemoAsync(fatima, demo)).GetProperty("status").GetString());
        var kinds = approved.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("kind").GetString()).ToList();
        Assert.Equal(["submitted", "stepStarted", "approved", "stepApproved", "completed"], kinds);
        Assert.DoesNotContain(await Rows(mariam, "/api/approvals/inbox?take=100"), r => r.GetProperty("id").GetGuid() == id);

        // Approving again is refused, and the submitter was told in the bell.
        Assert.Equal(HttpStatusCode.Conflict, (await mariam.PostAsJsonAsync($"/api/approvals/requests/{id}/approve", new { })).StatusCode);
        var told = await Rows(fatima, "/api/notifications/inbox?take=50");
        Assert.Contains(told, n => n.GetProperty("notificationKind").GetString() == "approvals.decided" && n.GetProperty("bodyEn").GetString()!.Contains("Office chairs for the new floor"));
        var needed = await Rows(mariam, "/api/notifications/inbox?take=50");
        Assert.Contains(needed, n => n.GetProperty("notificationKind").GetString() == "approvals.requested" && n.GetProperty("bodyEn").GetString()!.Contains("Office chairs for the new floor"));
    }

    [Fact]
    public async Task A_rejection_needs_a_reason_releases_the_record_and_the_record_can_be_sent_again()
    {
        using var fatima = await fixture.FatimaAsync();
        using var mariam = await fixture.MariamAsync();
        var demo = await NewDemoAsync(fatima, 9000m, "Forklift service");
        var id = (await SubmitAsync(fatima, demo)).GetProperty("id").GetGuid();

        var silent = await mariam.PostAsJsonAsync($"/api/approvals/requests/{id}/reject", new { });
        Assert.Equal(HttpStatusCode.BadRequest, silent.StatusCode);
        var body = await Json(silent);
        Assert.Equal("approvalsRejectNeedsComment", body.GetProperty("errors").GetProperty("comment")[0].GetProperty("code").GetString());

        var rejected = await Ok(await mariam.PostAsJsonAsync($"/api/approvals/requests/{id}/reject", new { comment = "The quote is out of date." }));
        Assert.Equal("rejected", rejected.GetProperty("status").GetString());
        Assert.Equal("The quote is out of date.", rejected.GetProperty("decisionComment").GetString());
        var record = await DemoAsync(fatima, demo);
        Assert.Equal("rejected", record.GetProperty("status").GetString());
        Assert.True(record.GetProperty("canUpdate").GetBoolean());

        // Changed and sent again: a second request, the first kept in the history.
        var edited = await Ok(await fatima.PutAsJsonAsync($"/api/approvals/demo/{demo}", new { title = "Forklift service (new quote)", amount = 8800m, currency = "AED", version = record.GetProperty("version").GetUInt32() }));
        Assert.Equal("8800", edited.GetProperty("amount").GetString());
        var second = await SubmitAsync(fatima, demo);
        Assert.NotEqual(id, second.GetProperty("id").GetGuid());
        var forRecord = await Ok(await fatima.GetAsync($"/api/approvals/requests/for-record?recordType=approvals.demo_requests&recordId={demo}"));
        Assert.Equal(second.GetProperty("id").GetGuid(), forRecord.GetProperty("latest").GetProperty("id").GetGuid());
        Assert.True(forRecord.GetProperty("locked").GetBoolean());
        var told = await Rows(fatima, "/api/notifications/inbox?take=50");
        Assert.Contains(told, n => n.GetProperty("bodyEn").GetString()!.Contains("The quote is out of date."));
    }

    [Fact]
    public async Task Only_the_submitter_recalls_a_request_and_the_record_is_released()
    {
        using var fatima = await fixture.FatimaAsync();
        using var mariam = await fixture.MariamAsync();
        var demo = await NewDemoAsync(fatima, 6000m, "Cooling units");
        var id = (await SubmitAsync(fatima, demo)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await mariam.PostAsJsonAsync($"/api/approvals/requests/{id}/recall", new { })).StatusCode);
        var recalled = await Ok(await fatima.PostAsJsonAsync($"/api/approvals/requests/{id}/recall", new { comment = "Wrong supplier." }));
        Assert.Equal("recalled", recalled.GetProperty("status").GetString());
        Assert.Equal("draft", (await DemoAsync(fatima, demo)).GetProperty("status").GetString());
        Assert.DoesNotContain(await Rows(mariam, "/api/approvals/inbox?take=100"), r => r.GetProperty("id").GetGuid() == id);
        Assert.Equal(HttpStatusCode.Conflict, (await fatima.PostAsJsonAsync($"/api/approvals/requests/{id}/recall", new { })).StatusCode);
        Assert.Contains(await Rows(mariam, "/api/notifications/inbox?take=50"), n => n.GetProperty("notificationKind").GetString() == "approvals.recalled");
    }

    [Fact]
    public async Task Steps_run_in_sequence_and_a_step_of_all_needs_every_approver()
    {
        var (thirdId, third) = await ThirdAdministratorAsync("approver.third");
        using var _ = third;
        using var fatima = await fixture.FatimaAsync();
        using var mariam = await fixture.MariamAsync();
        var mariamId = await UserIdAsync(mariam, Env.Email(Env.TenantA, "admin"));
        // More specific than the seeded rule (priority 10): from AED 20,000, first Mariam, then Mariam and the third together.
        await RuleAsync(mariam, "Over twenty thousand " + Guid.NewGuid().ToString("N")[..6], 5, "amountAtLeast", 20000m,
        [
            new { stepName = "Finance", mode = "any", approvers = new[] { new { kind = "user", id = (Guid?)mariamId } } },
            new { stepName = "Both directors", mode = "all", approvers = new[] { new { kind = "user", id = (Guid?)mariamId }, new { kind = "user", id = (Guid?)thirdId } } },
        ]);
        var demo = await NewDemoAsync(fatima, 25000m, "Racking for the new warehouse");
        var request = await SubmitAsync(fatima, demo);
        var id = request.GetProperty("id").GetGuid();
        Assert.Equal(1, request.GetProperty("currentPosition").GetInt32());
        // Step 2 has not started: the third administrator has nothing to do yet.
        Assert.DoesNotContain(await Rows(third, "/api/approvals/inbox?take=100"), r => r.GetProperty("id").GetGuid() == id);

        var afterFirst = await Ok(await mariam.PostAsJsonAsync($"/api/approvals/requests/{id}/approve", new { }));
        Assert.Equal("pending", afterFirst.GetProperty("status").GetString());
        Assert.Equal(2, afterFirst.GetProperty("currentPosition").GetInt32());
        Assert.Contains(await Rows(third, "/api/approvals/inbox?take=100"), r => r.GetProperty("id").GetGuid() == id);

        var afterSecond = await Ok(await third.PostAsJsonAsync($"/api/approvals/requests/{id}/approve", new { }));
        Assert.Equal("pending", afterSecond.GetProperty("status").GetString());
        Assert.Equal("pending", (await DemoAsync(fatima, demo)).GetProperty("status").GetString());
        var done = await Ok(await mariam.PostAsJsonAsync($"/api/approvals/requests/{id}/approve", new { }));
        Assert.Equal("approved", done.GetProperty("status").GetString());
        Assert.Equal("approved", (await DemoAsync(fatima, demo)).GetProperty("status").GetString());
        Assert.All(done.GetProperty("steps").EnumerateArray(), s => Assert.Equal("approved", s.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task A_stand_in_decides_for_an_approver_who_is_away_and_the_history_says_on_whose_behalf()
    {
        var (_, third) = await ThirdAdministratorAsync("standin.third");
        using var _ = third;
        using var fatima = await fixture.FatimaAsync();
        using var mariam = await fixture.MariamAsync();
        var thirdUser = await UserIdAsync(mariam, Env.Email(Env.TenantA, "standin.third"));
        var mariamId = await UserIdAsync(mariam, Env.Email(Env.TenantA, "admin"));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        // A rule that asks Mariam alone, above every other rule of the tests.
        await RuleAsync(mariam, "Only Mariam " + Guid.NewGuid().ToString("N")[..6], 1, "amountAtLeast", 90000m,
            [new { stepName = "Mariam", mode = "any", approvers = new[] { new { kind = "user", id = (Guid?)mariamId } } }]);

        var demo = await NewDemoAsync(fatima, 95000m, "Network switches");
        var id = (await SubmitAsync(fatima, demo)).GetProperty("id").GetGuid();
        Assert.DoesNotContain(await Rows(third, "/api/approvals/inbox?take=100"), r => r.GetProperty("id").GetGuid() == id);
        Assert.Equal(HttpStatusCode.Forbidden, (await third.PostAsJsonAsync($"/api/approvals/requests/{id}/approve", new { })).StatusCode);

        var given = await Ok(await mariam.PostAsJsonAsync("/api/approvals/delegations", new { toEmail = Env.Email(Env.TenantA, "standin.third"), startsOn = today, endsOn = today.AddDays(5), isEnabled = true, note = "Away at a trade fair" }), HttpStatusCode.Created);
        Assert.True(given.GetProperty("isActive").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await mariam.PostAsJsonAsync("/api/approvals/delegations", new { toEmail = Env.Email(Env.TenantA, "standin.third"), startsOn = today, endsOn = today.AddDays(400), isEnabled = true })).StatusCode);
        Assert.Contains(await Rows(third, "/api/approvals/delegations?take=20"), r => r.GetProperty("id").GetGuid() == given.GetProperty("id").GetGuid());
        // The stand-in cannot change what they were given.
        Assert.Equal(HttpStatusCode.NotFound, (await third.PutAsJsonAsync($"/api/approvals/delegations/{given.GetProperty("id").GetGuid()}",
            new { toEmail = Env.Email(Env.TenantA, "standin.third"), startsOn = today, endsOn = today, isEnabled = false, version = given.GetProperty("version").GetUInt32() })).StatusCode);

        Assert.Contains(await Rows(third, "/api/approvals/inbox?take=100"), r => r.GetProperty("id").GetGuid() == id);
        var approved = await Ok(await third.PostAsJsonAsync($"/api/approvals/requests/{id}/approve", new { comment = "On Mariam's behalf" }));
        Assert.Equal("approved", approved.GetProperty("status").GetString());
        var approval = approved.GetProperty("events").EnumerateArray().First(e => e.GetProperty("kind").GetString() == "approved");
        Assert.Equal("Third standin.third", approval.GetProperty("actorNameEn").GetString());
        Assert.Equal("Mariam Al Mansoori", approval.GetProperty("onBehalfNameEn").GetString());

        // A switched-off stand-in gives nothing; a stand-in for nobody is refused.
        var off = await Ok(await mariam.PutAsJsonAsync($"/api/approvals/delegations/{given.GetProperty("id").GetGuid()}",
            new { toEmail = Env.Email(Env.TenantA, "standin.third"), startsOn = today, endsOn = today.AddDays(5), isEnabled = false, version = given.GetProperty("version").GetUInt32() }));
        Assert.False(off.GetProperty("isActive").GetBoolean());
        var second = await NewDemoAsync(fatima, 96000m, "Network cabinets");
        var secondId = (await SubmitAsync(fatima, second)).GetProperty("id").GetGuid();
        Assert.DoesNotContain(await Rows(third, "/api/approvals/inbox?take=100"), r => r.GetProperty("id").GetGuid() == secondId);
        Assert.Equal(HttpStatusCode.BadRequest, (await mariam.PostAsJsonAsync("/api/approvals/delegations", new { toEmail = "nobody@nowhere.example", startsOn = today, endsOn = today, isEnabled = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await mariam.PostAsJsonAsync("/api/approvals/delegations", new { toEmail = Env.Email(Env.TenantA, "admin"), startsOn = today, endsOn = today, isEnabled = true })).StatusCode);
    }

    [Fact]
    public async Task A_rule_needs_valid_steps_and_a_record_nobody_may_approve_is_refused_at_submission()
    {
        using var mariam = await fixture.MariamAsync();
        using var fatima = await fixture.FatimaAsync();
        var bad = await mariam.PostAsJsonAsync("/api/approvals/rules", new { ruleName = " ", recordType = "nothing.here", conditionKind = "amountAbove", steps = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var errors = (await Json(bad)).GetProperty("errors");
        Assert.True(errors.TryGetProperty("ruleName", out _));
        Assert.True(errors.TryGetProperty("recordType", out _));
        Assert.True(errors.TryGetProperty("thresholdValue", out _));

        var fatimaId = await UserIdAsync(mariam, Env.Email(Env.TenantA, "admin.ar"));
        // A rule with no steps says "no approval needed": a record that meets it is approved at once.
        var exempt = await RuleAsync(mariam, "Small " + Guid.NewGuid().ToString("N")[..6], 2, "amountAtLeast", 77000m, []);
        var exemptDemo = await NewDemoAsync(fatima, 77100m, "Exempt by its rule");
        var exempted = await SubmitAsync(fatima, exemptDemo);
        Assert.Equal("approved", exempted.GetProperty("status").GetString());
        Assert.Equal(exempt, exempted.GetProperty("ruleId").GetGuid());
        // Fatima is the only approver and also the one who sends: nobody else can approve.
        var onlyFatima = await RuleAsync(mariam, "Only Fatima " + Guid.NewGuid().ToString("N")[..6], 1, "amountAtLeast", 40000m,
            [new { stepName = "Fatima", mode = "any", approvers = new[] { new { kind = "user", id = (Guid?)fatimaId } } }]);
        var demo = await NewDemoAsync(fatima, 45000m, "Crane hire");
        var refused = await fatima.PostAsJsonAsync("/api/approvals/requests", new { recordType = "approvals.demo_requests", recordId = demo });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("approvalsNoApprover", (await Json(refused)).GetProperty("errors").GetProperty("recordType")[0].GetProperty("code").GetString());
        Assert.Equal("draft", (await DemoAsync(fatima, demo)).GetProperty("status").GetString());
        // Put it away: the rules of the other tests must not meet it.
        var fatimaRule = await Ok(await mariam.GetAsync($"/api/approvals/rules/{onlyFatima}"));
        await Ok(await mariam.PutAsJsonAsync($"/api/approvals/rules/{onlyFatima}", new
        {
            ruleName = fatimaRule.GetProperty("ruleName").GetString(), recordType = "approvals.demo_requests", isEnabled = false, priority = 1, conditionKind = "amountAtLeast", thresholdValue = 40000m,
            steps = new[] { new { stepName = "Fatima", mode = "any", approvers = new[] { new { kind = "user", id = (Guid?)fatimaId } } } }, version = fatimaRule.GetProperty("version").GetUInt32(),
        }));

        // A duplicate name is refused, and a stale version is a conflict.
        var name = "Dup " + Guid.NewGuid().ToString("N")[..6];
        var id = await RuleAsync(mariam, name, 50, "always", null, [new { stepName = "A", mode = "any", approvers = new[] { new { kind = "user", id = (Guid?)fatimaId } } }]);
        Assert.Equal(HttpStatusCode.BadRequest, (await mariam.PostAsJsonAsync("/api/approvals/rules", new { ruleName = name, recordType = "approvals.demo_requests", conditionKind = "always", steps = new[] { new { stepName = "A", mode = "any", approvers = new[] { new { kind = "user", id = (Guid?)fatimaId } } } } })).StatusCode);
        var rule = await Ok(await mariam.GetAsync($"/api/approvals/rules/{id}"));
        var update = new { ruleName = name, recordType = "approvals.demo_requests", isEnabled = false, priority = 50, conditionKind = "always", steps = new[] { new { stepName = "B", mode = "all", approvers = new[] { new { kind = "user", id = (Guid?)fatimaId } } } }, version = rule.GetProperty("version").GetUInt32() };
        var saved = await Ok(await mariam.PutAsJsonAsync($"/api/approvals/rules/{id}", update));
        Assert.Equal("B", saved.GetProperty("steps")[0].GetProperty("stepName").GetString());
        Assert.False(saved.GetProperty("isEnabled").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await mariam.PutAsJsonAsync($"/api/approvals/rules/{id}", update)).StatusCode);
    }

    [Fact]
    public async Task Everything_needs_its_permission_and_the_viewer_reads_but_does_not_act()
    {
        using var viewer = await fixture.ViewerAsync();
        using var none = await fixture.NoAccessAsync();
        using var fatima = await fixture.FatimaAsync();
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/approvals/rules")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/approvals/requests")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/approvals/rules", new { })).StatusCode);
        var demo = await NewDemoAsync(fatima, 5200m, "Permission check");
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/approvals/requests", new { recordType = "approvals.demo_requests", recordId = demo })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await none.GetAsync("/api/approvals/inbox")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await none.GetAsync("/api/approvals/requests")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await none.GetAsync("/api/approvals/demo")).StatusCode);
        // A person who may send records but not change this kind of record is refused with a reason.
        var id = (await SubmitAsync(fatima, demo)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"/api/approvals/requests/{id}/approve", new { })).StatusCode);
    }

    [Fact]
    public async Task Another_workspace_sees_none_of_it()
    {
        using var fatima = await fixture.FatimaAsync();
        var demo = await NewDemoAsync(fatima, 8000m, "Tenant A only");
        var id = (await SubmitAsync(fatima, demo)).GetProperty("id").GetGuid();
        using var b = await Env.SignInAsync(Env.Email(Env.TenantB, "admin"));
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/approvals/requests/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/approvals/demo/{demo}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.PostAsJsonAsync($"/api/approvals/requests/{id}/approve", new { })).StatusCode);
        Assert.DoesNotContain(await Rows(b, "/api/approvals/requests?take=200"), r => r.GetProperty("id").GetGuid() == id);
        Assert.DoesNotContain("Tenant A only", await (await b.GetAsync("/api/approvals/requests?take=200")).Content.ReadAsStringAsync());
        var submitB = await b.PostAsJsonAsync("/api/approvals/requests", new { recordType = "approvals.demo_requests", recordId = demo });
        Assert.Equal(HttpStatusCode.NotFound, submitB.StatusCode);
    }
}
