using System.Text.RegularExpressions;
using Erp.Gates.Tests.Infrastructure;
using Erp.Testing;

namespace Erp.Gates.Tests.Rules;

/// <summary>
/// Everything a user can do on a screen can be done through the documented API (p15): every call a
/// screen's code makes (<c>api("GET", "/api/...")</c>, a <c>fetch("/api/...")</c>, a link to an
/// <c>/api/...</c> download) goes to a path, and for <c>api(...)</c> calls a method, that the API
/// description the running app serves documents. A screen that reaches for an undocumented route fails
/// here, so the description stays the whole contract. Reads the web source, not a browser run.
/// </summary>
public sealed partial class ScreenApiCallsGateTests(GateFixture fixture)
{
    /// <summary>Calls the screens make to routes that are not part of the documented data API, each with the reason.</summary>
    private static readonly string[] NotDescribed =
    [
        "/api/openapi/v1.json",
    ];

    [Fact]
    public async Task Every_call_the_screens_make_goes_to_a_documented_operation()
    {
        using var client = fixture.Env.CreateClient();
        var document = await OpenApiDocument.LoadAsync(client);
        var operations = new List<(string Method, string Path)>();
        foreach (var path in document.Root.GetProperty("paths").EnumerateObject())
        {
            foreach (var method in path.Value.EnumerateObject())
            {
                operations.Add((method.Name.ToUpperInvariant(), path.Name));
            }
        }

        var problems = new List<string>();
        var calls = new HashSet<string>(StringComparer.Ordinal);
        var files = 0;
        foreach (var file in WebSources())
        {
            files++;
            var text = File.ReadAllText(file);
            var name = System.IO.Path.GetRelativePath(Repo.Root, file);

            // A call with its method: api("PUT", `/api/x/${id}`, ...), api<T>("GET", "/api/x").
            var withMethod = new HashSet<int>();
            foreach (Match call in ApiCall().Matches(text))
            {
                withMethod.Add(call.Groups["path"].Index);
                var method = call.Groups["method"].Value;
                var path = Normalise(call.Groups["path"].Value);
                if (Skip(path)) continue;
                calls.Add($"{method} {path}");
                if (!operations.Any(o => o.Method == method && Matches(path, o.Path)))
                {
                    problems.Add($"{name}: {method} {path} is not a documented operation");
                }
            }
            // Any other mention of an API route (fetch, a download link, an endpoint kept in a constant).
            foreach (Match mention in ApiPath().Matches(text))
            {
                if (withMethod.Contains(mention.Groups["path"].Index)) continue;
                var path = Normalise(mention.Groups["path"].Value);
                // A literal that ends in a slash is a prefix the code tests a route against, not a route.
                if (Skip(path) || mention.Groups["path"].Value.EndsWith('/')) continue;
                calls.Add($"* {path}");
                if (!operations.Any(o => Matches(path, o.Path)))
                {
                    problems.Add($"{name}: {path} is not a documented path");
                }
            }
        }
        Assert.True(problems.Count == 0, $"{problems.Count} calls of the screens go to routes the API description lacks:\n" + string.Join("\n", problems.Distinct().Take(60)));
        Assert.True(files >= Ratchet.Min("rules.screenSourceFilesScanned"), $"{files} screen source files scanned");
        Assert.True(calls.Count >= Ratchet.Min("rules.screenApiCallsChecked"), $"{calls.Count} distinct screen calls checked");
    }

    [Fact]
    public void The_scan_understands_calls_with_a_method_and_bare_routes()
    {
        // The scan itself, on its own samples: a call it could not read would pass the gate unseen.
        var sample = "await api<Foo>(\"PUT\", `/api/jobs/schedules/${schedule.id}`, body); fetch('/api/x/y?z=1'); const u = \"/api/a/b\";";
        var calls = ApiCall().Matches(sample).Select(m => (m.Groups["method"].Value, Normalise(m.Groups["path"].Value))).ToList();
        Assert.Equal([("PUT", "/api/jobs/schedules/{x}")], calls);
        var mentions = ApiPath().Matches(sample).Select(m => Normalise(m.Groups["path"].Value)).ToList();
        Assert.Contains("/api/x/y", mentions);
        Assert.Contains("/api/a/b", mentions);
    }

    /// <summary>
    /// A route the code writes against a documented one, segment by segment. A segment the code
    /// computes (<c>{x}</c>: an id, or the key of a list or a kind of record the module's routes name
    /// one by one) matches any documented segment; a documented template segment matches any segment.
    /// </summary>
    internal static bool Matches(string screen, string documented)
    {
        var a = screen.Trim('/').Split('/');
        var b = documented.Trim('/').Split('/');
        return a.Length == b.Length && a.Zip(b).All(pair =>
            pair.Second.StartsWith('{') || pair.First.Contains("{x}", StringComparison.Ordinal) ||
            string.Equals(pair.First, pair.Second, StringComparison.Ordinal));
    }

    private static bool Skip(string path) => NotDescribed.Contains(path, StringComparer.Ordinal);

    /// <summary>The route as the API describes it: a template expression becomes {x}, the query and fragment go.</summary>
    private static string Normalise(string raw)
    {
        var path = TemplateExpression().Replace(raw, "{x}");
        var cut = path.IndexOfAny(['?', '#']);
        path = (cut >= 0 ? path[..cut] : path).TrimEnd('/');
        // A computed query string glued to the route (`/revoke${query}`): not part of the route.
        return QueryTail().Replace(path, "");
    }

    private static IEnumerable<string> WebSources() =>
        Directory.EnumerateFiles(Repo.PathOf("web", "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".ts", StringComparison.Ordinal) || f.EndsWith(".tsx", StringComparison.Ordinal))
            .Where(f => !f.Contains(".test.", StringComparison.Ordinal) && !f.Contains($"{System.IO.Path.DirectorySeparatorChar}test{System.IO.Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    [GeneratedRegex(@"(?<=[A-Za-z0-9_-])\{x\}$")]
    private static partial Regex QueryTail();

    [GeneratedRegex(@"\$\{(?:[^{}]|\{[^{}]*\})*\}")]
    private static partial Regex TemplateExpression();

    /// <summary>api(...) or api&lt;T&gt;(...) with a literal method and a literal or template route.</summary>
    [GeneratedRegex(@"\bapi(?:<[^()]*?>)?\(\s*""(?<method>GET|POST|PUT|DELETE)""\s*,\s*[`""'](?<path>/api/(?:[^`""'$]|\$\{(?:[^{}]|\{[^{}]*\})*\})*)[`""']")]
    private static partial Regex ApiCall();

    /// <summary>Any string or template literal that is an API route.</summary>
    [GeneratedRegex(@"[`""'](?<path>/api/(?:[^`""'$\s]|\$\{(?:[^{}]|\{[^{}]*\})*\})*)[`""']")]
    private static partial Regex ApiPath();
}
