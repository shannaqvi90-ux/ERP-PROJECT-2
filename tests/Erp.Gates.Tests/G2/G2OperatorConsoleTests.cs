using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Gates.Tests.Infrastructure;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Modules.Platform.Operators;
using Erp.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Gates.Tests.G2;

/// <summary>Its own gate pair and the operator console over it, with two operator accounts (one may change, one may only look).</summary>
public sealed class OperatorConsoleGateFixture : IAsyncLifetime
{
    public const string Password = "Gate-Operator-2026";

    public ErpTestEnvironment Env { get; private set; } = null!;

    public WebApplication Console { get; private set; } = null!;

    private readonly string _webRoot = Path.Combine(Path.GetTempPath(), "erp-gate-operator-" + Guid.NewGuid().ToString("N"));

    public async ValueTask InitializeAsync()
    {
        Env = await ErpTestEnvironment.StartGateAsync();
        // A web root with the console's page, so the page's route is mapped as in the image.
        Directory.CreateDirectory(_webRoot);
        await File.WriteAllTextAsync(Path.Combine(_webRoot, "operator.html"), "<!doctype html><title>console</title>");
        Console = OperatorConsoleHost.Build(Env.Factory.Services, b => b.WebHost.UseTestServer(), _webRoot);
        await Console.StartAsync();
        await using var admin = await Env.OpenAdminAsync();
        foreach (var (email, permissions) in new[] { ("manage@gate.test", OperatorPermissions.All.ToArray()), ("look@gate.test", new[] { OperatorPermissions.Read }) })
        {
            await ExecAsync(admin, """
                INSERT INTO platform.operators (id, email, email_normalized, display_name, language, password_hash, permissions, created_by, updated_by)
                VALUES (gen_random_uuid(), @e, @e, 'Gate operator', 'en', @h, @p, 'gate', 'gate')
                """, ("e", email), ("h", PasswordHasher.Hash(Password, 10_000)), ("p", permissions));
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Console.DisposeAsync();
        await Env.DisposeAsync();
        Directory.Delete(_webRoot, recursive: true);
    }

    public static async Task ExecAsync(Npgsql.NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }
        await command.ExecuteNonQueryAsync();
    }
}

/// <summary>
/// G1 and G2 for the platform operator console (p17 round 3), a surface of its own beside the workspaces' application:
/// every console route declares exactly one operator permission (reads the read one, changes the manage one) or sits on the
/// reviewed list of routes open without a session (tests/Gates/operator-console-anonymous.txt), checked with planted
/// self-tests; nothing opens without an operator session, a workspace user's session opens nothing (as either cookie or a
/// bearer token), an operator who may only look is refused every change; the workspaces' application maps none of the
/// console's routes and no module's catalogue holds an operator permission (so no workspace role can grant one); and an
/// operator's change to one workspace leaves every other workspace's plan, audit trail and sign-in status as they were.
/// </summary>
public sealed class G2OperatorConsoleTests(OperatorConsoleGateFixture fixture) : IClassFixture<OperatorConsoleGateFixture>
{
    private ErpTestEnvironment Env => fixture.Env;

    private IReadOnlyList<RouteEndpoint> ConsoleEndpoints => OperatorConsoleHost.Endpoints(fixture.Console);

    private static string Key(RouteEndpoint e) =>
        $"{string.Join("|", e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"])} {e.RoutePattern.RawText}";

    private IEnumerable<(string Method, string Path, string Permission)> Permissioned(string code) =>
        ConsoleEndpoints.Where(e => e.Metadata.GetMetadata<OperatorPermissionAttribute>() is not null)
            .Select(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Single(), e.RoutePattern.RawText!.Replace("{code}", code, StringComparison.Ordinal),
                e.Metadata.GetMetadata<OperatorPermissionAttribute>()!.Permission));

    private HttpClient Client(string? cookie = null)
    {
        var client = fixture.Console.GetTestServer().CreateClient();
        client.DefaultRequestHeaders.Add(OperatorConsoleHost.RequestHeader, "1");
        if (cookie is not null)
        {
            client.DefaultRequestHeaders.Add("Cookie", cookie);
        }
        return client;
    }

    private async Task<HttpClient> OperatorAsync(string email)
    {
        using var anonymous = Client();
        var response = await anonymous.PostAsJsonAsync("/api/operator/session", new { email, password = OperatorConsoleGateFixture.Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Client(response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(OperatorConsoleHost.CookieName + "=", StringComparison.Ordinal)).Split(';')[0]);
    }

    private static async Task<HttpStatusCode> SendAsync(HttpClient client, string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method != "GET")
        {
            request.Content = JsonContent.Create(new { plan = "standard", module = "demo", on = false, retentionDays = 30, format = "csv", code = "gate-made", nameEn = "G", nameAr = "ج", adminEmail = "a@gate.example", adminName = "A" });
        }
        return (await client.SendAsync(request)).StatusCode;
    }

    [Fact]
    public void Every_console_route_declares_one_operator_permission_or_is_reviewed_open_and_changes_need_the_manage_permission()
    {
        Assert.Empty(OperatorConsoleHost.AuthorisationProblems(ConsoleEndpoints));
        var reviewed = Repo.ReadReviewedList("tests/Gates/operator-console-anonymous.txt");
        Assert.All(reviewed, r => Assert.False(string.IsNullOrWhiteSpace(r.Reason), $"{r.Entry} needs a reason"));
        var open = ConsoleEndpoints.Where(e => e.Metadata.GetMetadata<OperatorAnonymousAttribute>() is not null).Select(Key).Order(StringComparer.Ordinal).ToList();
        Assert.Equal([.. reviewed.Select(r => r.Entry).Order(StringComparer.Ordinal)], open);
        Assert.True(Permissioned("x").Count() >= 13, "console routes under a permission");
    }

    [Fact]
    public void Self_test_the_declaration_check_catches_a_route_with_no_permission_two_permissions_a_foreign_one_or_a_change_under_the_read_one()
    {
        static RouteEndpoint Planted(string method, params object[] metadata) =>
            new(_ => Task.CompletedTask, RoutePatternFactory.Parse("/api/operator/planted"), 0, new EndpointMetadataCollection([new HttpMethodMetadata([method]), .. metadata]), "planted");
        Assert.NotEmpty(OperatorConsoleHost.AuthorisationProblems([Planted("GET")]));
        Assert.NotEmpty(OperatorConsoleHost.AuthorisationProblems([Planted("GET", new OperatorPermissionAttribute(OperatorPermissions.Read), new OperatorPermissionAttribute(OperatorPermissions.Manage))]));
        Assert.NotEmpty(OperatorConsoleHost.AuthorisationProblems([Planted("GET", new OperatorPermissionAttribute("contacts.contacts.read"))]));
        Assert.NotEmpty(OperatorConsoleHost.AuthorisationProblems([Planted("POST", new OperatorPermissionAttribute(OperatorPermissions.Read))]));
        Assert.NotEmpty(OperatorConsoleHost.AuthorisationProblems([Planted("POST", new OperatorPermissionAttribute(OperatorPermissions.Manage), new OperatorAnonymousAttribute("why"))]));
        Assert.Empty(OperatorConsoleHost.AuthorisationProblems([Planted("POST", new OperatorPermissionAttribute(OperatorPermissions.Manage))]));
        // And the console refuses to start with such a route: the check runs at start-up.
        Assert.Contains(OperatorConsoleHost.AuthorisationProblems([Planted("DELETE")]), p => p.Contains("exactly one", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Nothing_opens_without_an_operator_session_and_a_workspace_session_opens_nothing()
    {
        var (token, _) = await Env.SignInForTokenAsync(Env.Email(Env.TenantA, "admin"));
        foreach (var (method, path, _) in Permissioned(Env.TenantB.Code))
        {
            using var anonymous = Client();
            Assert.True(await SendAsync(anonymous, method, path) == HttpStatusCode.Unauthorized, $"{method} {path} without a session");
            foreach (var carrier in new[] { $"{SessionAuthenticationDefaults.CookieName}={token}", $"{OperatorConsoleHost.CookieName}={token}" })
            {
                using var tenantUser = Client(carrier);
                tenantUser.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                Assert.True(await SendAsync(tenantUser, method, path) == HttpStatusCode.Unauthorized, $"{method} {path} with a workspace session as {carrier.Split('=')[0]}");
            }
        }
    }

    [Fact]
    public async Task An_operator_who_may_only_look_reads_but_is_refused_every_change()
    {
        using var look = await OperatorAsync("look@gate.test");
        foreach (var (method, path, permission) in Permissioned(Env.TenantB.Code))
        {
            var status = await SendAsync(look, method, path);
            if (permission == OperatorPermissions.Manage)
            {
                Assert.True(status == HttpStatusCode.Forbidden, $"{method} {path}: {status}");
            }
            else
            {
                Assert.True(status == HttpStatusCode.OK, $"{method} {path}: {status}");
            }
        }
        await using var admin = await Env.OpenAdminAsync();
        Assert.Equal(0L, await DbCatalog.ScalarAsync<long>(admin, "SELECT count(*) FROM tenancy.tenants WHERE code = 'gate-made'"));
    }

    [Fact]
    public async Task The_workspaces_application_maps_no_console_route_and_no_workspace_role_can_hold_an_operator_permission()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        foreach (var (method, path, _) in Permissioned(Env.TenantA.Code).Append(("POST", "/api/operator/session", "")))
        {
            Assert.True(await SendAsync(admin, method, path) == HttpStatusCode.NotFound, $"{method} {path} on the workspaces' application");
        }
        var routes = Env.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().Select(e => e.RoutePattern.RawText ?? "");
        Assert.DoesNotContain(routes, r => r.StartsWith("/api/operator", StringComparison.OrdinalIgnoreCase));
        var catalog = Env.Factory.Services.GetRequiredService<ModuleCatalog>();
        Assert.All(OperatorPermissions.All, p => Assert.False(catalog.IsPermission(p), $"{p} is in a module's catalogue"));
        // A role that names one is refused like any unknown permission.
        var response = await admin.PostAsJsonAsync("/api/identity/roles", new { nameEn = "Gate operator role", nameAr = "دور المشغّل", permissions = OperatorPermissions.All });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("permissions", out _), "refused on its permissions");
    }

    [Fact]
    public async Task An_operators_change_to_one_workspace_leaves_every_other_workspace_as_it_was()
    {
        const string Fingerprint = """
            SELECT (SELECT md5(string_agg(row_to_json(p)::text, '|' ORDER BY p.id)) FROM platform.tenant_plans p WHERE p.tenant_id = @t)
                || (SELECT count(*)::text FROM audit.entries WHERE tenant_id = @t)
                || (SELECT status FROM tenancy.tenants WHERE id = @t)
            """;
        await using var db = await Env.OpenAdminAsync();
        var before = await DbCatalog.ScalarAsync<string>(db, Fingerprint, ("t", Env.TenantA.Id));
        using var manage = await OperatorAsync("manage@gate.test");
        var b = Env.TenantB.Code;
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await manage.PostAsJsonAsync($"/api/operator/workspaces/{b}/modules", new { module = "demo", on = false })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await manage.PostAsJsonAsync($"/api/operator/workspaces/{b}/plan", new { plan = "standard" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await manage.PostAsJsonAsync($"/api/operator/workspaces/{b}/suspend", new { })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await manage.PostAsJsonAsync($"/api/operator/workspaces/{b}/reactivate", new { })).StatusCode);
            Assert.Equal(before, await DbCatalog.ScalarAsync<string>(db, Fingerprint, ("t", Env.TenantA.Id)));
            // The workspace that was changed did change, and its own trail says so.
            Assert.True(await DbCatalog.ScalarAsync<long>(db, "SELECT count(*) FROM audit.entries WHERE tenant_id = @t AND correlation_id LIKE 'operator:manage@gate.test:%'", ("t", Env.TenantB.Id)) >= 3);
            // One workspace's detail names no other workspace's data.
            var detail = await manage.GetStringAsync($"/api/operator/workspaces/{b}");
            Assert.DoesNotContain(Env.TenantA.Code, detail, StringComparison.Ordinal);
            Assert.DoesNotContain(Env.TenantA.NameEn, detail, StringComparison.Ordinal);
        }
        finally
        {
            await OperatorConsoleGateFixture.ExecAsync(db, "UPDATE platform.tenant_plans SET plan_key = 'full', modules = '{demo}', max_users = NULL, max_storage_bytes = NULL, state = 'active' WHERE tenant_id = @t; UPDATE tenancy.tenants SET status = 'active' WHERE id = @t",
                ("t", Env.TenantB.Id));
        }
    }
}
