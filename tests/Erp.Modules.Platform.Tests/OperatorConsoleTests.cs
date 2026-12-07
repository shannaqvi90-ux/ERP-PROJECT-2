using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Modules.Platform.Operators;
using Erp.Modules.Platform.Plans;
using Erp.Modules.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Platform.Tests;

/// <summary>A test module that needs the demo module, to exercise the dependency rules of the switch (a test host only).</summary>
public sealed class NeedsDemoModule : ErpModule
{
    public override string Name => "needsdemo";
    public override bool Switchable => true;
    public override string NameEn => "Notes digest";
    public override string NameAr => "ملخص الملاحظات";
    public override IReadOnlyList<string> Requires => ["demo"];
    public override void Register(ModuleBuilder module)
    {
    }
}

/// <summary>
/// The platform operator console (p17 round 3): its own sign-in and accounts, its two permissions, every workspace with its plan, modules,
/// use and state, the changes (create, plan, modules, suspend, reactivate, close), the full export of a closing workspace, the operator
/// log; and around it: the workspaces' application maps none of its routes, a workspace session opens nothing there, the older
/// <c>tenant activate</c> no longer reopens a workspace the platform closed, and a closed workspace's data is deleted only after its
/// retention period, everywhere, leaving a record without its data.
/// </summary>
[Collection(PlatformCollection.Name)]
public sealed class OperatorConsoleTests(PlatformFixture fixture) : IAsyncLifetime
{
    private const string Password = "Operator-Pass-2026";
    private WebApplication _console = null!;

    public async ValueTask InitializeAsync()
    {
        _console = OperatorConsoleHost.Build(fixture.Env.Factory.Services, b => b.WebHost.UseTestServer());
        await _console.StartAsync();
        await AccountAsync("manager@platform.test", [OperatorPermissions.Read, OperatorPermissions.Manage]);
        await AccountAsync("looker@platform.test", [OperatorPermissions.Read]);
        await AccountAsync("arabic@platform.test", [OperatorPermissions.Read, OperatorPermissions.Manage], "ar");
    }

    public async ValueTask DisposeAsync() => await _console.DisposeAsync();

    private Task AccountAsync(string email, string[] permissions, string language = "en") => fixture.SqlAsync("""
        INSERT INTO platform.operators (id, email, email_normalized, display_name, language, password_hash, permissions, created_by, updated_by)
        VALUES (gen_random_uuid(), @e, @e, 'Operator', @l, @h, @p, 'tests', 'tests')
        ON CONFLICT (email_normalized) DO UPDATE SET permissions = excluded.permissions, failed_count = 0, locked_until = NULL, is_active = true, password_hash = excluded.password_hash, language = excluded.language
        """, ("e", email), ("l", language), ("h", PasswordHasher.Hash(Password, 10_000)), ("p", permissions));

    private HttpClient Client(string? language = null)
    {
        var client = _console.GetTestServer().CreateClient();
        client.DefaultRequestHeaders.Add(OperatorConsoleHost.RequestHeader, "1");
        if (language is not null)
        {
            client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        }
        return client;
    }

    /// <summary>A client carrying the operator session's cookie (the test server keeps no cookie jar).</summary>
    private async Task<HttpClient> SignInAsync(string email)
    {
        using var anonymous = Client();
        var response = await anonymous.PostAsJsonAsync("/api/operator/session", new { email, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(OperatorConsoleHost.CookieName + "=", StringComparison.Ordinal));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        var client = Client();
        client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        return client;
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpClient client, HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 || response.Content.Headers.ContentType?.MediaType == "application/zip" ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private Task ResetBAsync() => fixture.SqlAsync(
        "UPDATE platform.tenant_plans SET plan_key = 'starter', source = 'operator', modules = '{}', max_users = 50, max_storage_bytes = 53687091200, state = 'active', closed_at = NULL, retention_until = NULL, " +
        "licence_id = NULL, licence_holder = NULL, licence_valid_until = NULL, licence_grace_days = NULL WHERE tenant_id = @t; UPDATE tenancy.tenants SET status = 'active' WHERE id = @t", ("t", fixture.B.Id));

    private static IEnumerable<(string Method, string Path, string? Permission)> Routes(WebApplication console) =>
        OperatorConsoleHost.Endpoints(console)
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/operator", StringComparison.Ordinal))
            .Select(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Single(),
                e.RoutePattern.RawText!.Replace("{code}", "alnoor-x", StringComparison.Ordinal),
                e.Metadata.GetMetadata<OperatorPermissionAttribute>()?.Permission));

    [Fact]
    public async Task Every_console_route_needs_an_operator_session_and_a_workspace_session_opens_none()
    {
        var routes = Routes(_console).ToList();
        Assert.True(routes.Count >= 15, $"console routes: {routes.Count}");
        // A workspace administrator's own session, presented every way a browser or client could.
        var (token, _) = await fixture.Env.SignInForTokenAsync(fixture.Email(fixture.A));
        foreach (var (method, path, permission) in routes.Where(r => r.Permission is not null))
        {
            using var anonymous = Client();
            var (status, body) = await SendAsync(anonymous, new HttpMethod(method), path, method == "GET" ? null : new { });
            Assert.True(status == HttpStatusCode.Unauthorized, $"{method} {path} without a session: {status}");
            Assert.Equal("operator.signInRequired", body.GetProperty("code").GetString());
            foreach (var carrier in new[] { $"{SessionAuthenticationDefaults.CookieName}={token}", $"{OperatorConsoleHost.CookieName}={token}" })
            {
                using var tenantUser = Client();
                tenantUser.DefaultRequestHeaders.Add("Cookie", carrier);
                tenantUser.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                var (asTenant, _) = await SendAsync(tenantUser, new HttpMethod(method), path, method == "GET" ? null : new { });
                Assert.True(asTenant == HttpStatusCode.Unauthorized, $"{method} {path} with a workspace session ({carrier.Split('=')[0]}): {asTenant}");
            }
        }
    }

    [Fact]
    public async Task The_workspaces_application_maps_no_operator_route()
    {
        using var admin = await fixture.Env.SignInAsync(fixture.Email(fixture.A));
        foreach (var (method, path, _) in Routes(_console))
        {
            var (status, _) = await SendAsync(admin, new HttpMethod(method), path, method == "GET" ? null : new { });
            Assert.True(status == HttpStatusCode.NotFound, $"{method} {path} on the workspaces' application: {status}");
        }
        var paths = fixture.Env.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().Select(e => e.RoutePattern.RawText ?? "");
        Assert.DoesNotContain(paths, p => p.Contains("/operator", StringComparison.OrdinalIgnoreCase));
        // The console's permissions are in no module's catalogue: no workspace role can hold them.
        var catalog = fixture.Env.Factory.Services.GetRequiredService<ModuleCatalog>();
        Assert.All(OperatorPermissions.All, p => Assert.False(catalog.IsPermission(p), p));
    }

    [Fact]
    public async Task An_operator_who_may_only_look_is_refused_every_change_and_nothing_changes()
    {
        using var looker = await SignInAsync("looker@platform.test");
        var before = await fixture.ScalarAsync<string>("SELECT plan_key || state || array_to_string(modules, ',') FROM platform.tenant_plans WHERE tenant_id = @t", ("t", fixture.B.Id));
        foreach (var (method, path, permission) in Routes(_console).Where(r => r.Permission == OperatorPermissions.Manage))
        {
            var (status, body) = await SendAsync(looker, new HttpMethod(method), path.Replace("alnoor-x", fixture.B.Code, StringComparison.Ordinal),
                new { plan = "full", module = "demo", on = true, retentionDays = 30, format = "csv", code = "looker-made", nameEn = "X", nameAr = "س", adminEmail = "a@b.example", adminName = "A" });
            Assert.True(status == HttpStatusCode.Forbidden, $"{method} {path}: {status}");
            Assert.Equal("operator.forbidden", body.GetProperty("code").GetString());
        }
        Assert.Equal(before, await fixture.ScalarAsync<string>("SELECT plan_key || state || array_to_string(modules, ',') FROM platform.tenant_plans WHERE tenant_id = @t", ("t", fixture.B.Id)));
        Assert.Null(await fixture.ScalarOrNullAsync("SELECT id FROM tenancy.tenants WHERE code = 'looker-made'"));
        var (listed, list) = await SendAsync(looker, HttpMethod.Get, "/api/operator/workspaces");
        Assert.Equal(HttpStatusCode.OK, listed);
        Assert.Contains(list.GetProperty("workspaces").EnumerateArray(), w => w.GetProperty("code").GetString() == fixture.A.Code);
    }

    [Fact]
    public async Task A_wrong_password_and_an_unknown_address_get_the_same_refusal_and_five_in_a_row_pause_the_account()
    {
        await AccountAsync("pausing@platform.test", [OperatorPermissions.Read]);
        using var client = Client();
        var unknown = await client.PostAsJsonAsync("/api/operator/session", new { email = "nobody@platform.test", password = Password });
        var wrong = await client.PostAsJsonAsync("/api/operator/session", new { email = "pausing@platform.test", password = "not-the-password" });
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal((await unknown.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString(), (await wrong.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        for (var i = 0; i < OperatorStore.FailuresBeforePause - 1; i++)
        {
            await client.PostAsJsonAsync("/api/operator/session", new { email = "pausing@platform.test", password = "not-the-password" });
        }
        var paused = await client.PostAsJsonAsync("/api/operator/session", new { email = "pausing@platform.test", password = Password });
        Assert.Equal(HttpStatusCode.TooManyRequests, paused.StatusCode);
        Assert.True(await fixture.ScalarAsync<long>("SELECT count(*) FROM platform.operator_events WHERE operator_email = 'pausing@platform.test' AND outcome = 'refused'") >= 5);
        // Without the request header (a page of another site), nothing is even checked.
        using var bare = _console.GetTestServer().CreateClient();
        var forged = await bare.PostAsJsonAsync("/api/operator/session", new { email = "manager@platform.test", password = Password });
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
    }

    [Fact]
    public async Task The_console_lists_every_workspace_with_plan_modules_use_and_state_and_changes_only_the_one_named()
    {
        using var manager = await SignInAsync("manager@platform.test");
        var aBefore = await fixture.ScalarAsync<string>("SELECT plan_key || state || array_to_string(modules, ',') || updated_at::text FROM platform.tenant_plans WHERE tenant_id = @t", ("t", fixture.A.Id));
        try
        {
            var (_, list) = await SendAsync(manager, HttpMethod.Get, "/api/operator/workspaces");
            var a = list.GetProperty("workspaces").EnumerateArray().Single(w => w.GetProperty("code").GetString() == fixture.A.Code);
            Assert.Equal("full", a.GetProperty("planKey").GetString());
            Assert.Equal("active", a.GetProperty("state").GetString());
            Assert.Contains("demo", a.GetProperty("modules").EnumerateArray().Select(m => m.GetString()));
            Assert.True(a.GetProperty("limits").EnumerateArray().Single(l => l.GetProperty("limit").GetString() == "users").GetProperty("used").GetInt64() > 0);
            var b = list.GetProperty("workspaces").EnumerateArray().Single(w => w.GetProperty("code").GetString() == fixture.B.Code);
            Assert.Equal(50, b.GetProperty("limits").EnumerateArray().Single(l => l.GetProperty("limit").GetString() == "users").GetProperty("max").GetInt64());

            var (on, row) = await SendAsync(manager, HttpMethod.Post, $"/api/operator/workspaces/{fixture.B.Code}/modules", new { module = "demo", on = true });
            Assert.Equal(HttpStatusCode.OK, on);
            Assert.Contains("demo", row.GetProperty("modules").EnumerateArray().Select(m => m.GetString()));
            // Twice: said plainly, in the operator's language, with the module's name (not its id).
            var (again, refusal) = await SendAsync(manager, HttpMethod.Post, $"/api/operator/workspaces/{fixture.B.Code}/modules", new { module = "demo", on = true });
            Assert.Equal(HttpStatusCode.Conflict, again);
            Assert.Equal("platform.moduleAlreadyOn", refusal.GetProperty("code").GetString());
            Assert.Contains("Team notes", refusal.GetProperty("title").GetString());

            var (planned, planRow) = await SendAsync(manager, HttpMethod.Post, $"/api/operator/workspaces/{fixture.B.Code}/plan", new { plan = "standard" });
            Assert.Equal(HttpStatusCode.OK, planned);
            Assert.Equal("standard", planRow.GetProperty("planKey").GetString());

            // The change is in the workspace's own audit trail, naming the operator; and in the operator log.
            Assert.True(await fixture.ScalarAsync<long>(
                "SELECT count(*) FROM audit.entries WHERE tenant_id = @t AND table_name = 'tenant_plans' AND correlation_id = 'operator:manager@platform.test:platform-moduleOn' AND actor_kind = 'operator'", ("t", fixture.B.Id)) >= 1);
            Assert.True(await fixture.ScalarAsync<long>(
                "SELECT count(*) FROM platform.operator_events WHERE operator_email = 'manager@platform.test' AND action = 'plan' AND workspace_id = @t AND outcome = 'done'", ("t", fixture.B.Id)) >= 1);
            var (_, events) = await SendAsync(manager, HttpMethod.Get, "/api/operator/events");
            Assert.Contains(events.GetProperty("events").EnumerateArray(), e => e.GetProperty("action").GetString() == "moduleOn" && e.GetProperty("workspaceCode").GetString() == fixture.B.Code);

            // The other workspace did not move.
            Assert.Equal(aBefore, await fixture.ScalarAsync<string>("SELECT plan_key || state || array_to_string(modules, ',') || updated_at::text FROM platform.tenant_plans WHERE tenant_id = @t", ("t", fixture.A.Id)));
            var (unknown, _) = await SendAsync(manager, HttpMethod.Get, "/api/operator/workspaces/no-such-workspace");
            Assert.Equal(HttpStatusCode.NotFound, unknown);
        }
        finally
        {
            await ResetBAsync();
        }
    }

    [Fact]
    public async Task Closing_stops_the_workspace_offers_its_full_export_to_the_operator_and_reactivating_brings_it_back()
    {
        // An operator whose account is in Arabic gets every message in Arabic.
        using var manager = await SignInAsync("arabic@platform.test");
        try
        {
            // No retention period given and none configured: refused (the product never picks one).
            var (noPeriod, why) = await SendAsync(manager, HttpMethod.Post, $"/api/operator/workspaces/{fixture.B.Code}/close", new { });
            Assert.Equal(HttpStatusCode.Conflict, noPeriod);
            Assert.Equal("platform.retentionNotSet", why.GetProperty("code").GetString());
            Assert.Contains(why.GetProperty("title").GetString()!, c => c is >= '؀' and <= 'ۿ');

            // The export is handed out only while a workspace is closing.
            var (active, notClosing) = await SendAsync(manager, HttpMethod.Post, $"/api/operator/workspaces/{fixture.B.Code}/export", new { format = "csv" });
            Assert.Equal(HttpStatusCode.Conflict, active);
            Assert.Equal("operator.exportNotClosing", notClosing.GetProperty("code").GetString());

            var (closed, row) = await SendAsync(manager, HttpMethod.Post, $"/api/operator/workspaces/{fixture.B.Code}/close", new { retentionDays = 30 });
            Assert.Equal(HttpStatusCode.OK, closed);
            Assert.Equal("closing", row.GetProperty("state").GetString());
            Assert.False(row.GetProperty("deletionDue").GetBoolean());
            await Assert.ThrowsAnyAsync<Exception>(() => fixture.Env.SignInAsync(fixture.Email(fixture.B)));

            var response = await manager.PostAsJsonAsync($"/api/operator/workspaces/{fixture.B.Code}/export", new { format = "csv" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
            using (var zip = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read))
            {
                Assert.Contains(zip.Entries, e => e.FullName == "manifest.json");
                var users = zip.Entries.Single(e => e.FullName == "data/identity.users.csv");
                using var reader = new StreamReader(users.Open());
                var text = await reader.ReadToEndAsync();
                Assert.Contains(fixture.Email(fixture.B), text, StringComparison.OrdinalIgnoreCase);
                // Only this workspace's rows.
                Assert.DoesNotContain(fixture.Email(fixture.A), text, StringComparison.OrdinalIgnoreCase);
            }

            var (back, again) = await SendAsync(manager, HttpMethod.Post, $"/api/operator/workspaces/{fixture.B.Code}/reactivate", new { });
            Assert.Equal(HttpStatusCode.OK, back);
            Assert.Equal("active", again.GetProperty("state").GetString());
            using var b = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
            var (plan, _) = await SendAsync(b, HttpMethod.Get, "/api/platform/plan");
            Assert.Equal(HttpStatusCode.OK, plan);
        }
        finally
        {
            await ResetBAsync();
        }
    }

    [Fact]
    public async Task An_operator_creates_a_workspace_on_a_plan_and_a_taken_code_is_refused_on_its_field()
    {
        using var manager = await SignInAsync("manager@platform.test");
        var code = "op-made-" + Guid.NewGuid().ToString("N")[..6];
        var (created, body) = await SendAsync(manager, HttpMethod.Post, "/api/operator/workspaces",
            new { code, nameEn = "Made by the console", nameAr = "أنشأتها وحدة التحكم", adminEmail = $"owner@{code}.example", adminName = "Owner", language = "ar", plan = "standard" });
        Assert.Equal(HttpStatusCode.Created, created);
        Assert.Equal(code, body.GetProperty("code").GetString());
        Assert.True(body.GetProperty("initialPassword").GetString()!.Length >= PasswordHasher.MinLength);
        var id = (Guid)(await fixture.ScalarOrNullAsync("SELECT id FROM tenancy.tenants WHERE code = @c", ("c", code)))!;
        Assert.Equal("standard", await fixture.ScalarAsync<string>("SELECT plan_key FROM platform.tenant_plans WHERE tenant_id = @t", ("t", id)));
        Assert.True(await fixture.ScalarAsync<long>("SELECT count(*) FROM audit.entries WHERE tenant_id = @t AND correlation_id = 'operator:manager@platform.test:platform-create'", ("t", id)) >= 1);

        var (taken, refusal) = await SendAsync(manager, HttpMethod.Post, "/api/operator/workspaces",
            new { code, nameEn = "Again", nameAr = "مرة أخرى", adminEmail = $"owner2@{code}.example", adminName = "Owner", language = "en", plan = "starter" });
        Assert.Equal(HttpStatusCode.Conflict, taken);
        Assert.True(refusal.GetProperty("errors").TryGetProperty("code", out _));
        var (invalid, problems) = await SendAsync(manager, HttpMethod.Post, "/api/operator/workspaces", new { code = "Bad Code", nameEn = "", nameAr = "", adminEmail = "x", adminName = "", language = "en" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid);
        Assert.Equal("tenancy.provision.code", problems.GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_older_tenant_activate_does_not_reopen_a_workspace_the_platform_closed()
    {
        try
        {
            await fixture.OperateAsync(fixture.B, services => services.GetRequiredService<PlanService>().CloseAsync(30, CancellationToken.None));
            var tenant = fixture.Env.Factory.Services.GetRequiredService<ModuleCatalog>().Modules.SelectMany(m => m.Commands).Single(c => c.Verb == "tenant");
            var exit = await tenant.Run(fixture.Env.Factory.Services, ["activate", "--code", fixture.B.Code, "--operator", "tests"], CancellationToken.None);
            Assert.NotEqual(0, exit);
            Assert.Equal("suspended", await fixture.ScalarAsync<string>("SELECT status FROM tenancy.tenants WHERE id = @t", ("t", fixture.B.Id)));
            Assert.Equal("closing", await fixture.ScalarAsync<string>("SELECT state FROM platform.tenant_plans WHERE tenant_id = @t", ("t", fixture.B.Id)));
            await Assert.ThrowsAnyAsync<Exception>(() => fixture.Env.SignInAsync(fixture.Email(fixture.B)));

            // Even if the sign-in status were turned back behind the plan's back, every request of the workspace is refused.
            await fixture.SqlAsync("UPDATE tenancy.tenants SET status = 'active' WHERE id = @t", ("t", fixture.B.Id));
            using var b = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
            var (status, _) = await SendAsync(b, HttpMethod.Post, "/api/contacts/contacts", new { kind = "company", nameEn = "Written after close" });
            Assert.Equal(HttpStatusCode.Unauthorized, status);
            var (jobs, _) = await SendAsync(b, HttpMethod.Post, "/api/jobs/jobs", new { type = "jobs.selfCheck" });
            Assert.Equal(HttpStatusCode.Unauthorized, jobs);
        }
        finally
        {
            await ResetBAsync();
        }
    }

    [Fact]
    public async Task A_closed_workspace_is_deleted_everywhere_only_after_its_retention_period_leaving_a_record_without_its_data()
    {
        var code = "purge-" + Guid.NewGuid().ToString("N")[..6];
        CreatedWorkspace created;
        await using (var scope = fixture.Env.Factory.Services.CreateAsyncScope())
        {
            created = await scope.ServiceProvider.GetRequiredService<IWorkspaceProvisioning>().CreateAsync(
                new NewWorkspace(code, "Purge Me LLC", "شركة للحذف", $"owner@{code}.example", "Owner", "en"), "operator:tests:create", CancellationToken.None);
        }
        var purge = fixture.Env.Factory.Services.GetRequiredService<WorkspacePurge>();
        const string Everywhere = """
            SELECT coalesce(sum(n), 0)::bigint FROM (
              SELECT (xpath('/row/n/text()', query_to_xml(format('SELECT count(*) AS n FROM %I.%I WHERE tenant_id = %L', table_schema, table_name, @t::text), false, true, '')))[1]::text::bigint AS n
                FROM information_schema.columns WHERE column_name = 'tenant_id' AND table_schema NOT IN ('pg_catalog', 'information_schema')
                 AND (table_schema, table_name) IN (SELECT table_schema, table_name FROM information_schema.tables WHERE table_type = 'BASE TABLE')) c
            """;
        Assert.True(await fixture.ScalarAsync<long>(Everywhere, ("t", created.Id)) > 5);
        var others = await fixture.ScalarAsync<long>(Everywhere, ("t", fixture.A.Id)) + await fixture.ScalarAsync<long>(Everywhere, ("t", fixture.B.Id));

        // Active: refused. Closing, retention running: refused. Nothing deleted either time.
        Assert.Equal("notClosing", (await Assert.ThrowsAsync<PlatformException>(() => purge.PurgeAsync(created.Id, "tests", CancellationToken.None))).Code);
        await fixture.OperateAsync(created.Id, services => services.GetRequiredService<PlanService>().CloseAsync(1, CancellationToken.None));
        Assert.Equal("retentionRunning", (await Assert.ThrowsAsync<PlatformException>(() => purge.PurgeAsync(created.Id, "tests", CancellationToken.None))).Code);
        Assert.DoesNotContain(await purge.DueAsync(CancellationToken.None), d => d.Id == created.Id);

        await fixture.SqlAsync("UPDATE platform.tenant_plans SET retention_until = now() - interval '1 minute' WHERE tenant_id = @t", ("t", created.Id));
        Assert.Single(await purge.DueAsync(CancellationToken.None), d => d.Id == created.Id);
        var result = await purge.PurgeAsync(created.Id, "tests", CancellationToken.None);
        Assert.True(result.Rows > 5 && result.Tables > 3, $"{result.Rows} rows in {result.Tables} tables");

        Assert.Equal(0, await fixture.ScalarAsync<long>(Everywhere, ("t", created.Id)));
        Assert.Null(await fixture.ScalarOrNullAsync("SELECT id FROM tenancy.tenants WHERE code = @c", ("c", code)));
        Assert.Equal(others, await fixture.ScalarAsync<long>(Everywhere, ("t", fixture.A.Id)) + await fixture.ScalarAsync<long>(Everywhere, ("t", fixture.B.Id)));
        // The record of the deletion holds no workspace data: no code, name, address, only the hash of the id and counts.
        var record = await fixture.ScalarAsync<string>("SELECT row_to_json(d)::text FROM platform.tenant_deletions d WHERE id = @id", ("id", result.DeletionId));
        Assert.Contains(WorkspacePurge.WorkspaceHash(created.Id), record);
        foreach (var data in new[] { code, "Purge Me", "شركة للحذف", "owner@", created.Id.ToString() })
        {
            Assert.DoesNotContain(data, record, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task The_switch_refuses_a_module_whose_needs_are_off_and_turning_off_one_another_needs_naming_both_in_each_language()
    {
        await using var host = fixture.Env.OverHost(new Dictionary<string, string?> { ["Erp:Testing:ExtraModules"] = typeof(NeedsDemoModule).AssemblyQualifiedName });
        var strings = host.Factory.Services.GetRequiredService<Erp.Kernel.Localization.StringCatalog>();
        var modules = host.Factory.Services.GetRequiredService<ModuleCatalog>();
        async Task OperateAsync(Func<PlanService, Task> change)
        {
            await using var scope = host.Factory.Services.CreateAsyncScope();
            var session = scope.ServiceProvider.GetRequiredService<Erp.Kernel.Data.ErpDbSession>();
            await session.BeginAsync(fixture.B.Id, null, "system");
            try
            {
                await change(scope.ServiceProvider.GetRequiredService<PlanService>());
                await session.CommitAsync();
            }
            catch
            {
                await session.RollbackAsync(CancellationToken.None);
                throw;
            }
        }
        try
        {
            var needs = await Assert.ThrowsAsync<PlatformException>(() => OperateAsync(p => p.SetModuleAsync("needsdemo", true, CancellationToken.None)));
            Assert.Equal("moduleNeeds", needs.Code);
            Assert.Equal("Notes digest needs Team notes, which is off. Turn Team notes on first.", PlatformMessages.Format(strings, modules, needs.Code, needs.Args, "en"));
            Assert.Contains("ملاحظات الفريق", PlatformMessages.Format(strings, modules, needs.Code, needs.Args, "ar"));
            Assert.Contains("ملخص الملاحظات", PlatformMessages.Format(strings, modules, needs.Code, needs.Args, "ar"));

            await OperateAsync(p => p.SetModuleAsync("demo", true, CancellationToken.None));
            await OperateAsync(p => p.SetModuleAsync("needsdemo", true, CancellationToken.None));
            var neededBy = await Assert.ThrowsAsync<PlatformException>(() => OperateAsync(p => p.SetModuleAsync("demo", false, CancellationToken.None)));
            Assert.Equal("moduleNeededBy", neededBy.Code);
            Assert.Contains("Notes digest", PlatformMessages.Format(strings, modules, neededBy.Code, neededBy.Args, "en"));
            Assert.DoesNotContain("needsdemo", PlatformMessages.Format(strings, modules, neededBy.Code, neededBy.Args, "ar"));
            Assert.Equal("demo,needsdemo", await fixture.ScalarAsync<string>("SELECT array_to_string(modules, ',') FROM platform.tenant_plans WHERE tenant_id = @t", ("t", fixture.B.Id)));
        }
        finally
        {
            await ResetBAsync();
        }
    }

    [Fact]
    public async Task Concurrent_creations_at_the_limit_add_exactly_as_many_users_as_the_plan_has_room_for()
    {
        var active = await fixture.ScalarAsync<long>("SELECT count(*) FROM identity.users WHERE tenant_id = @t AND is_active", ("t", fixture.B.Id));
        try
        {
            await fixture.SqlAsync("UPDATE platform.tenant_plans SET max_users = @n WHERE tenant_id = @t", ("n", (int)active + 1), ("t", fixture.B.Id));
            using var admin = await fixture.Env.SignInAsync(fixture.Email(fixture.B));
            var attempts = Enumerable.Range(0, 10).Select(i => SendAsync(admin, HttpMethod.Post, "/api/identity/users",
                new { email = $"race{i}@" + fixture.B.EmailDomain, displayName = $"Race {i}", language = "en", roleIds = Array.Empty<Guid>() }));
            var answers = await Task.WhenAll(attempts);
            Assert.Equal(1, answers.Count(a => a.Status == HttpStatusCode.Created));
            Assert.All(answers.Where(a => a.Status != HttpStatusCode.Created), a => Assert.Equal("plan.limit.users", a.Body.GetProperty("code").GetString()));
            Assert.Equal(active + 1, await fixture.ScalarAsync<long>("SELECT count(*) FROM identity.users WHERE tenant_id = @t AND is_active", ("t", fixture.B.Id)));
        }
        finally
        {
            await fixture.SqlAsync("DELETE FROM identity.users WHERE tenant_id = @t AND email_normalized LIKE 'race%@%'", ("t", fixture.B.Id));
            await ResetBAsync();
        }
    }
}
