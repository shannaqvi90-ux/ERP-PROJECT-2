using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Modules.Platform.Plans;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Platform.Tests;

/// <summary>
/// A module the workspace has off is gone for it, and only for it (p17): its endpoints answer like an unknown route,
/// its permissions are not in the session and cannot be put in a role, and turning it off never deletes data.
/// </summary>
[Collection(PlatformCollection.Name)]
public sealed class ModuleSwitchTests(PlatformFixture fixture)
{
    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpClient client, HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private static string Code(JsonElement body) => body.TryGetProperty("code", out var code) ? code.GetString() ?? "" : "";

    private static async Task<HashSet<string>> SessionPermissionsAsync(HttpClient client)
    {
        var (_, body) = await new ModuleSwitchTests(null!).SendCoreAsync(client);
        return body.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()!).ToHashSet();
    }

    private async Task<(HttpStatusCode, JsonElement)> SendCoreAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/auth/session");
        return (response.StatusCode, JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone());
    }

    [Fact]
    public async Task A_workspace_that_has_the_module_uses_it()
    {
        using var admin = await fixture.Env.SignInAsync(fixture.Email(fixture.A));
        var (status, list) = await SendAsync(admin, HttpMethod.Get, "/api/demo/notes");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(list.GetProperty("notes").GetArrayLength() >= 3);
        var (created, _) = await SendAsync(admin, HttpMethod.Post, "/api/demo/notes", new { title = "Switch test", body = "from A" });
        Assert.Equal(HttpStatusCode.Created, created);
        var permissions = await SessionPermissionsAsync(admin);
        Assert.Contains("demo.notes.read", permissions);
    }

    [Fact]
    public async Task A_module_that_is_off_answers_like_a_route_that_does_not_exist_and_leaves_no_trace_in_the_session()
    {
        using var admin = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
        var (unknownStatus, unknown) = await SendAsync(admin, HttpMethod.Get, "/api/nothing/here");
        var (listStatus, list) = await SendAsync(admin, HttpMethod.Get, "/api/demo/notes");
        var (createStatus, create) = await SendAsync(admin, HttpMethod.Post, "/api/demo/notes", new { title = "x" });
        var (otherStatus, other) = await SendAsync(admin, HttpMethod.Get, "/api/demo/not-a-route");
        Assert.Equal(HttpStatusCode.NotFound, unknownStatus);
        Assert.Equal(unknownStatus, listStatus);
        Assert.Equal(unknownStatus, createStatus);
        Assert.Equal(unknownStatus, otherStatus);
        foreach (var body in new[] { list, create, other })
        {
            Assert.Equal(Code(unknown), Code(body));
            Assert.Equal(unknown.GetProperty("title").GetString(), body.GetProperty("title").GetString());
            Assert.Equal(unknown.GetProperty("type").GetString(), body.GetProperty("type").GetString());
        }
        var permissions = await SessionPermissionsAsync(admin);
        Assert.DoesNotContain(permissions, p => p.StartsWith("demo.", StringComparison.Ordinal));
        var (_, session) = await SendAsync(admin, HttpMethod.Get, "/api/auth/session");
        Assert.DoesNotContain(session.GetProperty("menu").EnumerateArray(), m => m.GetProperty("key").GetString()!.StartsWith("demo.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_role_cannot_grant_the_permissions_of_a_module_that_is_off_and_the_list_of_permissions_leaves_them_out()
    {
        using var admin = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
        var (status, body) = await SendAsync(admin, HttpMethod.Post, "/api/identity/roles", new { nameEn = "Notes reader", nameAr = "قارئ الملاحظات", permissions = new[] { "demo.notes.read" } });
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("validation", Code(body));
        var (_, offered) = await SendAsync(admin, HttpMethod.Get, "/api/identity/permissions");
        Assert.DoesNotContain(offered.EnumerateArray(), p => p.GetProperty("key").GetString()!.StartsWith("demo.", StringComparison.Ordinal));

        using var other = await fixture.Env.SignInAsync(fixture.Email(fixture.A));
        var (_, offeredToA) = await SendAsync(other, HttpMethod.Get, "/api/identity/permissions");
        Assert.Contains(offeredToA.EnumerateArray(), p => p.GetProperty("key").GetString() == "demo.notes.read");
    }

    [Fact]
    public async Task Turning_a_module_on_and_off_for_one_workspace_never_changes_the_other_and_never_deletes_data()
    {
        var notesOfB = await fixture.ScalarAsync<long>("SELECT count(*) FROM demo.notes WHERE tenant_id = @t", ("t", fixture.B.Id));
        Assert.True(notesOfB >= 3, "workspace B keeps its notes while the module is off");
        try
        {
            await fixture.OperateAsync(fixture.B, async services => await services.GetRequiredService<PlanService>().SetModuleAsync("demo", true, CancellationToken.None));
            using var admin = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
            var (status, list) = await SendAsync(admin, HttpMethod.Get, "/api/demo/notes");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(notesOfB, list.GetProperty("notes").GetArrayLength());
            var (created, _) = await SendAsync(admin, HttpMethod.Post, "/api/demo/notes", new { title = "Written while on" });
            Assert.Equal(HttpStatusCode.Created, created);
            Assert.Contains("demo.notes.create", await SessionPermissionsAsync(admin));

            // The other workspace sees nothing of B's switch or B's notes.
            using var other = await fixture.Env.SignInAsync(fixture.Email(fixture.A));
            var (_, aList) = await SendAsync(other, HttpMethod.Get, "/api/demo/notes");
            Assert.DoesNotContain(aList.GetProperty("notes").EnumerateArray(), n => n.GetProperty("title").GetString() == "Written while on");
            // A request from a session that began while the module was on answers 404 the moment it is turned off.
            await fixture.OperateAsync(fixture.B, async services => await services.GetRequiredService<PlanService>().SetModuleAsync("demo", false, CancellationToken.None));
            Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(admin, HttpMethod.Get, "/api/demo/notes")).Status);
            Assert.Equal(notesOfB + 1, await fixture.ScalarAsync<long>("SELECT count(*) FROM demo.notes WHERE tenant_id = @t", ("t", fixture.B.Id)));
            await fixture.OperateAsync(fixture.B, async services => await services.GetRequiredService<PlanService>().SetModuleAsync("demo", true, CancellationToken.None));
            var (_, again) = await SendAsync(admin, HttpMethod.Get, "/api/demo/notes");
            Assert.Equal(notesOfB + 1, again.GetProperty("notes").GetArrayLength());
        }
        finally
        {
            await fixture.SqlAsync("UPDATE platform.tenant_plans SET modules = '{}' WHERE tenant_id = @t", ("t", fixture.B.Id));
        }
    }

    [Fact]
    public async Task A_kind_of_job_of_a_module_that_is_off_is_not_offered_and_cannot_be_started()
    {
        using var off = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
        var (_, types) = await SendAsync(off, HttpMethod.Get, "/api/jobs/types");
        Assert.DoesNotContain(types.EnumerateArray(), t => t.GetProperty("key").GetString() == "demo.digest");
        var (status, body) = await SendAsync(off, HttpMethod.Post, "/api/jobs/jobs", new { type = "demo.digest" });
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("validation", Code(body));
        using var on = await fixture.Env.SignInAsync(fixture.Email(fixture.A));
        var (_, onTypes) = await SendAsync(on, HttpMethod.Get, "/api/jobs/types");
        Assert.Contains(onTypes.EnumerateArray(), t => t.GetProperty("key").GetString() == "demo.digest");
        var (started, _) = await SendAsync(on, HttpMethod.Post, "/api/jobs/jobs", new { type = "demo.digest" });
        Assert.Equal(HttpStatusCode.Created, started);
    }

    [Fact]
    public async Task The_operator_is_refused_with_a_reason_in_both_languages_for_a_core_or_unknown_module()
    {
        var core = await Assert.ThrowsAsync<PlatformException>(() => fixture.OperateAsync(fixture.B, services => services.GetRequiredService<PlanService>().SetModuleAsync("contacts", true, CancellationToken.None)));
        Assert.Equal("moduleCore", core.Code);
        var unknown = await Assert.ThrowsAsync<PlatformException>(() => fixture.OperateAsync(fixture.B, services => services.GetRequiredService<PlanService>().SetModuleAsync("nonesuch", true, CancellationToken.None)));
        Assert.Equal("moduleUnknown", unknown.Code);
        var strings = fixture.Env.Factory.Services.GetRequiredService<Erp.Kernel.Localization.StringCatalog>();
        foreach (var code in new[] { "moduleCore", "moduleUnknown", "moduleNeeds", "moduleNeededBy", "planUnknown", "planFromLicence", "limitBelowUse", "licence.altered", "licence.expired", "licence.foreign" })
        {
            Assert.NotEqual("problem.platform." + code, strings.Get("problem.platform." + code, "en", "a", "b", "c"));
            Assert.Contains(strings.Get("problem.platform." + code, "ar", "a", "b", "c"), c => c is >= '؀' and <= 'ۿ');
        }
    }

    [Fact]
    public async Task The_workspace_sees_its_modules_and_its_plan_and_a_switch_is_in_the_audit_trail()
    {
        using var admin = await fixture.Env.SignInAsync(fixture.Email(fixture.A));
        var (status, modules) = await SendAsync(admin, HttpMethod.Get, "/api/platform/modules");
        Assert.Equal(HttpStatusCode.OK, status);
        var demo = modules.GetProperty("modules").EnumerateArray().Single(m => m.GetProperty("name").GetString() == "demo");
        Assert.True(demo.GetProperty("on").GetBoolean());
        Assert.False(demo.GetProperty("core").GetBoolean());
        Assert.Equal("ملاحظات الفريق", demo.GetProperty("nameAr").GetString());
        Assert.True(modules.GetProperty("modules").EnumerateArray().Single(m => m.GetProperty("name").GetString() == "contacts").GetProperty("core").GetBoolean());

        using var other = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
        var (_, bModules) = await SendAsync(other, HttpMethod.Get, "/api/platform/modules");
        Assert.False(bModules.GetProperty("modules").EnumerateArray().Single(m => m.GetProperty("name").GetString() == "demo").GetProperty("on").GetBoolean());

        var (_, plan) = await SendAsync(admin, HttpMethod.Get, "/api/platform/plan");
        Assert.Equal("full", plan.GetProperty("planKey").GetString());
        var users = plan.GetProperty("limits").EnumerateArray().Single(l => l.GetProperty("limit").GetString() == "users");
        Assert.True(users.GetProperty("used").GetInt64() > 0);
        Assert.Equal(JsonValueKind.Null, users.GetProperty("max").ValueKind);

        await fixture.OperateAsync(fixture.B, async services => await services.GetRequiredService<PlanService>().SetModuleAsync("demo", true, CancellationToken.None));
        try
        {
            var audited = await fixture.ScalarAsync<long>(
                "SELECT count(*) FROM audit.entries WHERE tenant_id = @t AND table_name = 'tenant_plans' AND actor_kind = 'system'", ("t", fixture.B.Id));
            Assert.True(audited >= 1, "the switch is in the audit trail");
        }
        finally
        {
            await fixture.SqlAsync("UPDATE platform.tenant_plans SET modules = '{}' WHERE tenant_id = @t", ("t", fixture.B.Id));
        }
    }

    [Fact]
    public async Task The_session_names_the_modules_the_workspace_has_off_so_their_screens_answer_as_unknown_pages()
    {
        using var on = await fixture.Env.SignInAsync(fixture.Email(fixture.A));
        var (_, a) = await SendAsync(on, HttpMethod.Get, "/api/auth/session");
        Assert.False(a.TryGetProperty("modulesOff", out _), "a workspace with every module on carries no list");
        using var off = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
        var (_, b) = await SendAsync(off, HttpMethod.Get, "/api/auth/session");
        Assert.Equal(["demo"], b.GetProperty("modulesOff").EnumerateArray().Select(m => m.GetString()));
    }
}
