using System.Net;
using System.Text.RegularExpressions;
using Erp.Gates.Tests.Infrastructure;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.Gates.Tests.G2;

/// <summary>
/// G2 below the endpoint (gate backlog row 31, critic p07 round 10, plant P11): an endpoint's one
/// permission decides whether it answers, not what the answer holds. <c>/api/audit/actors</c> with
/// <c>var mayReadEmails = true;</c> gave every person's sign-in address to a caller holding
/// <c>audit.log.read</c> without <c>identity.users.read</c>, and every G2 test passed: none looked inside
/// an answer for data another permission guards. Here, for every permission of the catalogue, a user
/// holding exactly that permission reads every GET endpoint it opens (the ones a caller can name without
/// knowing a record's id: lists, pickers, summaries, the session), and no answer may hold the address of
/// any account but the caller's own, unless the permission is reviewed in
/// <c>tests/Gates/personal-address-readers.txt</c>. Addresses are matched as whole addresses, any letter
/// case, in the answer as sent (JSON or a file).
/// </summary>
public sealed class G2PersonalAddressTests(G2Fixture fixture) : IClassFixture<G2Fixture>
{
    public const string ReviewedFile = "tests/Gates/personal-address-readers.txt";

    private ErpTestEnvironment Env => fixture.Env;

    [Fact]
    public async Task No_answer_shows_another_persons_address_to_a_caller_whose_permission_does_not_read_people()
    {
        var reviewed = Reviewed();
        var catalog = Env.Factory.Services.GetRequiredService<ModuleCatalog>();
        Assert.All(reviewed.Keys, p => Assert.Contains(p, catalog.PermissionKeys));
        var result = await PersonalAddressCheck.RunAsync(Env, Env.Factory, EndpointInventory.From(Env.Factory.Services), reviewed.Keys.ToHashSet(StringComparer.Ordinal));
        TestContext.Current.TestOutputHelper?.WriteLine($"{result.Permissions} permissions held alone, {result.Endpoints} endpoints read, {result.Answers} answers, " +
                                                        $"{result.AnswersWithData} with a 2xx body, {result.AddressesKnown} account addresses looked for");
        Assert.True(result.Problems.Count == 0, string.Join("\n", result.Problems.Take(60)));
        // Every reviewed permission must still open an endpoint that shows addresses: a stale line is removed.
        Assert.True(result.ReviewedSeen.SetEquals(reviewed.Keys), "Reviewed but no endpoint it opens answers another person's address (remove the line): " +
            string.Join(", ", reviewed.Keys.Except(result.ReviewedSeen)));
        Assert.True(result.Permissions >= Ratchet.Min("g2.personalAddressPermissions"), $"g2.personalAddressPermissions: {result.Permissions}; ratchet minimum {Ratchet.Min("g2.personalAddressPermissions")}");
        Assert.True(result.Endpoints >= Ratchet.Min("g2.personalAddressEndpoints"), $"g2.personalAddressEndpoints: {result.Endpoints}; ratchet minimum {Ratchet.Min("g2.personalAddressEndpoints")}");
        Assert.True(result.AddressesKnown >= Ratchet.Min("g2.personalAddressesKnown"), $"g2.personalAddressesKnown: {result.AddressesKnown}; ratchet minimum {Ratchet.Min("g2.personalAddressesKnown")}");
    }

    /// <summary>Self-test (plant P11's shape): an endpoint under a permission of its own that answers the
    /// people it lists with their addresses is reported, and with the plant off (names only) it is not.</summary>
    [Fact]
    public async Task The_check_catches_an_endpoint_that_answers_peoples_addresses_under_another_permission()
    {
        await using var planted = new ErpAppFactory(PersonalAddressPlantModule.Settings(Env.Factory.Settings));
        var plant = planted.Services.GetRequiredService<PersonalAddressPlantModule.Switch>();
        var endpoints = EndpointInventory.From(planted.Services).Where(e => e.Pattern.StartsWith("/api/peopleplant/", StringComparison.Ordinal)).ToList();
        Assert.Single(endpoints);
        plant.Addresses = [Env.Email(Env.TenantA, "admin")];
        plant.On = true;
        var caught = await PersonalAddressCheck.RunAsync(Env, planted, endpoints, new HashSet<string>(StringComparer.Ordinal));
        Assert.Single(caught.Problems);
        Assert.Contains("GET /api/peopleplant/team", caught.Problems[0], StringComparison.Ordinal);
        Assert.Contains(PersonalAddressPlantModule.Permission, caught.Problems[0], StringComparison.Ordinal);
        // Reviewed, the same answer passes and the review is seen to be used.
        var allowed = await PersonalAddressCheck.RunAsync(Env, planted, endpoints, new HashSet<string>([PersonalAddressPlantModule.Permission], StringComparer.Ordinal));
        Assert.Empty(allowed.Problems);
        Assert.Contains(PersonalAddressPlantModule.Permission, allowed.ReviewedSeen);
        // In another letter case it is still the address.
        plant.Addresses = [Env.Email(Env.TenantA, "admin").ToUpperInvariant()];
        Assert.Single((await PersonalAddressCheck.RunAsync(Env, planted, endpoints, new HashSet<string>(StringComparer.Ordinal))).Problems);
        plant.On = false;
        var clean = await PersonalAddressCheck.RunAsync(Env, planted, endpoints, new HashSet<string>(StringComparer.Ordinal));
        Assert.Empty(clean.Problems);
        Assert.Equal(1, clean.AnswersWithData);
    }

    [Fact]
    public void The_address_finder_matches_whole_addresses_in_any_case_and_not_inside_longer_ones()
    {
        var known = new HashSet<string>(["admin@a.example", "x.y@b.example"], StringComparer.OrdinalIgnoreCase);
        Assert.Equal(["admin@a.example"], PersonalAddressCheck.Find("{\"email\":\"ADMIN@A.EXAMPLE\"}", known));
        Assert.Equal(["x.y@b.example"], PersonalAddressCheck.Find("by x.y@b.example, at noon", known));
        Assert.Empty(PersonalAddressCheck.Find("superadmin@a.example and admin@a.example.org", known));
        // JSON-escaped and percent-encoded forms of the at sign are addresses too.
        Assert.Equal(["admin@a.example"], PersonalAddressCheck.Find("admin\\u0040a.example", known));
        Assert.Equal(["admin@a.example"], PersonalAddressCheck.Find("mailto:admin%40a.example", known));
    }

    private static Dictionary<string, string> Reviewed()
    {
        var lines = File.ReadAllLines(Repo.PathOf(ReviewedFile.Split('/')));
        var reviewed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in lines.Where(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#')))
        {
            var cut = raw.IndexOf('#');
            Assert.True(cut > 0 && raw[(cut + 1)..].Trim().Length > 0, $"{ReviewedFile}: '{raw}' has no reason");
            reviewed.Add(raw[..cut].Trim(), raw[(cut + 1)..].Trim());
        }
        return reviewed;
    }
}

/// <summary>The personal address check, reusable by its self-test.</summary>
public static class PersonalAddressCheck
{
    public sealed record Result(IReadOnlyList<string> Problems, int Permissions, int Endpoints, int Answers, int AnswersWithData, int AddressesKnown, HashSet<string> ReviewedSeen);

    /// <summary>
    /// For each permission that <paramref name="endpoints"/> declare (GET, no route value), a user of
    /// tenant A holding exactly that permission reads each such endpoint through <paramref name="factory"/>;
    /// an answer holding an account address other than the caller's is a problem unless the permission is in
    /// <paramref name="reviewed"/>.
    /// </summary>
    public static async Task<Result> RunAsync(ErpTestEnvironment env, ErpAppFactory factory, IReadOnlyList<ApiEndpoint> endpoints, IReadOnlySet<string> reviewed)
    {
        var known = await AddressesAsync(env);
        var readable = endpoints.Where(e => !e.IsAnonymous && e.Method == "GET" && e.RouteParameters.Count == 0).ToList();
        var problems = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int permissions = 0, answers = 0, withData = 0;
        using var admin = await SignInAsync(env, factory, env.Email(env.TenantA, "admin"));
        foreach (var group in readable.GroupBy(e => e.Permission).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var permission = group.Key;
            var run = Guid.NewGuid().ToString("N")[..8];
            var email = $"g2.address.{permission.Replace('.', '-')}.{run}@{env.TenantA.EmailDomain}";
            // Role names are unique in a workspace, and other G2 classes make "Only <permission>" roles.
            await G2PermissionTests.CreateUserHoldingAsync(admin, email, [permission], $"Address check {run} {permission}", $"فحص العناوين {run} {permission}");
            permissions++;
            using var caller = await SignInAsync(env, factory, email);
            foreach (var endpoint in group.OrderBy(e => e.Pattern, StringComparer.Ordinal))
            {
                using var response = await caller.GetAsync(endpoint.Pattern);
                answers++;
                if (!response.IsSuccessStatusCode)
                {
                    continue;
                }
                withData++;
                var body = await response.Content.ReadAsStringAsync();
                var shown = Find(body, known).Where(a => !string.Equals(a, email, StringComparison.OrdinalIgnoreCase)).ToList();
                if (shown.Count == 0)
                {
                    continue;
                }
                if (reviewed.Contains(permission))
                {
                    seen.Add(permission);
                    continue;
                }
                problems.Add($"{endpoint.Key} answers {shown.Count} other people's addresses (for example {shown[0]}) to a caller holding only {permission}, " +
                             $"which is not reviewed to read people ({G2PersonalAddressTests.ReviewedFile})");
            }
        }
        return new Result(problems, permissions, readable.Count, answers, withData, known.Count, seen);
    }

    /// <summary>Every account's address (both tenants: whatever tenant B's are doing in an answer to A
    /// is G1's to judge, and an address of B is no less another person's).</summary>
    private static async Task<HashSet<string>> AddressesAsync(ErpTestEnvironment env)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var connection = new NpgsqlConnection(env.AdminConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT email FROM identity.users", connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            known.Add(reader.GetString(0));
        }
        return known;
    }

    private static async Task<HttpClient> SignInAsync(ErpTestEnvironment env, ErpAppFactory factory, string email)
    {
        var (token, _) = await env.SignInForTokenAsync(email, factory);
        return env.ClientCarrying(SessionTokenCarriers.CookieName, token, factory);
    }

    private static readonly Regex Address = new(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+", RegexOptions.CultureInvariant);

    /// <summary>The known addresses <paramref name="text"/> holds as whole addresses (any case; the at sign
    /// also as <c>@</c> or <c>%40</c>).</summary>
    public static IReadOnlyList<string> Find(string text, HashSet<string> known)
    {
        var plain = text.Replace("\\u0040", "@", StringComparison.OrdinalIgnoreCase).Replace("%40", "@", StringComparison.Ordinal);
        var found = new List<string>();
        foreach (Match m in Address.Matches(plain))
        {
            // The known spelling (the set ignores case), once each.
            if (known.TryGetValue(m.Value, out var address) && !found.Contains(address, StringComparer.OrdinalIgnoreCase))
            {
                found.Add(address);
            }
        }
        return found;
    }
}
