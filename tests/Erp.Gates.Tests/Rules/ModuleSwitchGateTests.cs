using System.Net;
using System.Text.Json;
using Erp.Gates.Tests.Infrastructure;
using Erp.Kernel.Modules;
using Erp.Modules.Jobs.Contracts;
using Erp.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Gates.Tests.Rules;

/// <summary>One piece of a switchable module as the running app registered it.</summary>
public sealed record SwitchFacts(
    string Module,
    IReadOnlyList<(string Method, string Pattern, string? Owner, IReadOnlyList<string> Permissions)> Endpoints,
    IReadOnlyList<(string Key, string Permission)> Menu,
    IReadOnlyList<string> JobTypes,
    IReadOnlyList<string> Permissions);

/// <summary>
/// The module switch (p17) works only if everything a switchable module adds is tied to it: its endpoints are in its own
/// route group (the kernel answers 404 for them when it is off), each needs a permission of the module (a module that is off
/// grants none), its menu entries need one too, and its kinds of job start with its name (the job runner skips them
/// when it is off). A piece that ignores the switch is a hole: this is the check that finds it, with planted self-tests.
/// </summary>
public static class ModuleSwitchRules
{
    public static IEnumerable<string> Problems(SwitchFacts facts)
    {
        if (facts.Permissions.Count == 0)
        {
            yield return $"module '{facts.Module}' is switchable but declares no permission, so nothing could be refused to a workspace that has it off";
        }
        foreach (var (method, pattern, owner, permissions) in facts.Endpoints)
        {
            if (owner != facts.Module)
            {
                yield return $"{method} {pattern}: is not in the route group of module '{facts.Module}' (owner: {owner ?? "none"}), so the switch cannot answer 404 for it";
            }
            if (permissions.Count == 0 || permissions.Any(p => !p.StartsWith(facts.Module + ".", StringComparison.Ordinal)))
            {
                yield return $"{method} {pattern}: needs {(permissions.Count == 0 ? "no permission" : string.Join(", ", permissions))}, not a permission of module '{facts.Module}'";
            }
        }
        foreach (var (key, permission) in facts.Menu)
        {
            if (!permission.StartsWith(facts.Module + ".", StringComparison.Ordinal))
            {
                yield return $"menu entry '{key}': needs {permission}, not a permission of module '{facts.Module}', so it would show for a workspace that has the module off";
            }
        }
        foreach (var job in facts.JobTypes)
        {
            if (!job.StartsWith(facts.Module + ".", StringComparison.Ordinal))
            {
                yield return $"job type '{job}': does not start with '{facts.Module}.', so the job runner would run it for a workspace that has the module off";
            }
        }
    }
}

public sealed class ModuleSwitchGateTests(GateFixture fixture)
{
    private ErpTestEnvironment Env => fixture.Env;

    private IReadOnlyList<SwitchFacts> Facts()
    {
        var services = Env.Factory.Services;
        var catalog = services.GetRequiredService<ModuleCatalog>();
        var endpoints = services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        var jobs = services.GetRequiredService<IJobTypes>().All.Select(t => t.Key).ToList();
        return [.. catalog.SwitchableModules.Select(m => new SwitchFacts(
            m.Name,
            [.. endpoints.Where(e => e.Metadata.GetMetadata<ModuleOwnerMetadata>()?.Module == m.Name || (e.RoutePattern.RawText ?? "").StartsWith($"/api/{m.Name}/", StringComparison.Ordinal))
                .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"]).Select(method => (
                    method, "/" + (e.RoutePattern.RawText ?? "").TrimStart('/'), e.Metadata.GetMetadata<ModuleOwnerMetadata>()?.Module,
                    (IReadOnlyList<string>)e.Metadata.GetOrderedMetadata<Erp.Kernel.Security.RequiresPermissionAttribute>().Select(p => p.Permission).ToList())))],
            [.. m.Menu.Select(x => (x.Key, x.Permission))],
            [.. jobs.Where(j => j.StartsWith(m.Name + ".", StringComparison.Ordinal))],
            [.. m.Permissions.Select(p => p.Key)]))];
    }

    [Fact]
    public void Everything_a_switchable_module_adds_is_tied_to_the_switch()
    {
        var facts = Facts();
        Assert.True(facts.Count >= Ratchet.Min("rules.switchableModules"), $"rules.switchableModules: {facts.Count}; ratchet minimum {Ratchet.Min("rules.switchableModules")}");
        var problems = facts.SelectMany(ModuleSwitchRules.Problems).ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // Every job type of the product whose name starts with a switchable module's is that module's.
        var jobs = Env.Factory.Services.GetRequiredService<IJobTypes>().All.Select(t => t.Key).ToList();
        Assert.All(facts, f => Assert.Contains(jobs, j => j.StartsWith(f.Module + ".", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_piece_that_ignores_the_switch_is_caught()
    {
        var good = new SwitchFacts("shop", [("GET", "/api/shop/items", "shop", ["shop.items.read"])], [("shop.items", "shop.items.read")], ["shop.sync"], ["shop.items.read"]);
        Assert.Empty(ModuleSwitchRules.Problems(good));
        // An endpoint outside the module's route group.
        Assert.Single(ModuleSwitchRules.Problems(good with { Endpoints = [("GET", "/api/other/items", null, ["shop.items.read"])] }), p => p.Contains("route group", StringComparison.Ordinal));
        // An endpoint that needs another module's permission, or none.
        Assert.Single(ModuleSwitchRules.Problems(good with { Endpoints = [("GET", "/api/shop/items", "shop", ["contacts.contacts.read"])] }));
        Assert.Single(ModuleSwitchRules.Problems(good with { Endpoints = [("GET", "/api/shop/items", "shop", [])] }));
        // A menu entry any user of the workspace would see.
        Assert.Single(ModuleSwitchRules.Problems(good with { Menu = [("shop.items", "contacts.contacts.read")] }));
        // A job the runner would run for a workspace that has the module off.
        Assert.Single(ModuleSwitchRules.Problems(good with { JobTypes = ["jobs.shopSync"] }));
        // A switchable module with no permission at all.
        Assert.NotEmpty(ModuleSwitchRules.Problems(good with { Permissions = [], Endpoints = [], Menu = [], JobTypes = [] }));
    }

    [Fact]
    public async Task A_workspace_that_has_a_module_off_reaches_nothing_of_it_and_the_workspace_that_has_it_on_is_not_affected()
    {
        // The shared gate pair has every module on for both workspaces (the other gates must be able to write as either); this
        // test starts a pair of its own whose workspace B has the starter plan.
        await using var pair = await ErpTestEnvironment.StartGateAsync(new Dictionary<string, string?> { ["Erp:Seed:GateSecondPlan"] = "starter" });
        var services = pair.Factory.Services;
        var catalog = services.GetRequiredService<ModuleCatalog>();
        var endpoints = Facts().SelectMany(f => f.Endpoints).ToList();
        Assert.NotEmpty(endpoints);
        // B has every switchable module off, A has them on: an endpoint of one that B calls answers exactly as an unknown route.
        using var off = await pair.SignInAsync(pair.Email(pair.TenantB, "admin"));
        using var on = await pair.SignInAsync(pair.Email(pair.TenantA, "admin"));
        var (unknownStatus, unknownBody) = await Send(off, "GET", "/api/nothing/here");
        Assert.Equal(HttpStatusCode.NotFound, unknownStatus);
        var attacks = 0;
        foreach (var (_, pattern, _, _) in endpoints)
        {
            var path = System.Text.RegularExpressions.Regex.Replace(pattern, @"\{[^}]+\}", _ => Guid.NewGuid().ToString());
            foreach (var method in new[] { "GET", "POST", "PUT", "PATCH", "DELETE" })
            {
                var (status, body) = await Send(off, method, path, method is "GET" or "DELETE" ? null : "{}");
                attacks++;
                Assert.True(status == HttpStatusCode.NotFound && Shape(body) == Shape(unknownBody), $"{method} {path} as the workspace that has the module off: {(int)status} {body}");
            }
        }
        Assert.True(attacks >= Ratchet.Min("g1.moduleOffAttacks"), $"g1.moduleOffAttacks: {attacks}; ratchet minimum {Ratchet.Min("g1.moduleOffAttacks")}");
        // The module's menu entries, permissions and the workspace's role list leave it out; the other workspace still has them.
        var (_, session) = await Send(off, "GET", "/api/auth/session");
        var switchable = catalog.SwitchableModules.Select(m => m.Name).ToHashSet();
        using var document = JsonDocument.Parse(session);
        Assert.DoesNotContain(document.RootElement.GetProperty("permissions").EnumerateArray(), p => switchable.Contains(p.GetString()!.Split('.')[0]));
        Assert.DoesNotContain(document.RootElement.GetProperty("menu").EnumerateArray(), m => switchable.Contains(m.GetProperty("key").GetString()!.Split('.')[0]));
        var (_, onSession) = await Send(on, "GET", "/api/auth/session");
        using var onDocument = JsonDocument.Parse(onSession);
        Assert.Contains(onDocument.RootElement.GetProperty("permissions").EnumerateArray(), p => switchable.Contains(p.GetString()!.Split('.')[0]));
        var (_, onList) = await Send(on, "GET", endpoints.First(e => e.Method == "GET" && !e.Pattern.Contains('{')).Pattern);
        Assert.NotEqual(unknownBody, onList);
    }

    private async Task<(HttpStatusCode Status, string Body)> Send(HttpClient client, string method, string path, string? json = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (json is not null)
        {
            request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        }
        var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>What a refusal says apart from the trace id (which differs per request): type, title, status and code.</summary>
    private static string Shape(string body)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        return string.Join("|", new[] { "type", "title", "status", "code" }.Select(name => root.TryGetProperty(name, out var value) ? value.ToString() : ""));
    }
}
