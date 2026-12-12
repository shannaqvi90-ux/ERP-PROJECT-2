using System.Text.RegularExpressions;
using Erp.Gates.Tests.Infrastructure;
using Erp.Modules.Platform.Operators;
using Erp.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;

namespace Erp.Gates.Tests.Rules;

/// <summary>
/// Everything a user can do on a screen can be done through the documented API (p15): every call a
/// screen's code makes (<c>api("GET", "/api/...")</c>, a <c>fetch("/api/...")</c>, a link to an
/// <c>/api/...</c> download) goes to a path, and for <c>api(...)</c> calls a method, that the API
/// description the running app serves documents. A screen that reaches for an undocumented route fails
/// here, so the description stays the whole contract. Reads the web source, not a browser run.
/// Two pages are built from web/src (vite.config.ts), each served by its own process: the workspaces' application
/// (index.html, entry src/main.tsx) and the platform operator console (operator.html, entry src/operator.tsx, p17's
/// OperatorConsoleHost, which serves no API description). A file the operator page loads (its import graph) is checked against
/// the routes the operator console maps; every other file, and every file the workspaces' page loads, against the workspaces'
/// API description. A file both pages load is checked against both. No file goes unchecked.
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

        var console = await OperatorConsoleOperationsAsync();
        Assert.True(console.Count >= 10, $"{console.Count} operator console routes read; the console maps more");

        var sources = WebSources().ToList();
        var operatorPage = Reachable(Repo.PathOf("web", "src", "operator.tsx"), sources);
        var workspacePage = Reachable(Repo.PathOf("web", "src", "main.tsx"), sources);
        Assert.Contains(Repo.PathOf("web", "src", "modules", "platform", "operator", "OperatorApp.tsx"), operatorPage);
        Assert.Contains(Repo.PathOf("web", "src", "modules", "shell", "App.tsx"), workspacePage);
        Assert.DoesNotContain(Repo.PathOf("web", "src", "modules", "platform", "operator", "OperatorApp.tsx"), workspacePage);

        var problems = new List<string>();
        var calls = new HashSet<string>(StringComparer.Ordinal);
        var files = 0;
        foreach (var file in sources)
        {
            files++;
            var text = File.ReadAllText(file);
            var name = System.IO.Path.GetRelativePath(Repo.Root, file);
            var surfaces = new List<(string Label, List<(string Method, string Path)> Operations)>();
            if (operatorPage.Contains(file)) surfaces.Add(("the operator console's routes", console));
            if (workspacePage.Contains(file) || !operatorPage.Contains(file)) surfaces.Add(("the API description", operations));

            // A call with its method: api("PUT", `/api/x/${id}`, ...), api<T>("GET", "/api/x").
            var withMethod = new HashSet<int>();
            foreach (Match call in ApiCall().Matches(text))
            {
                withMethod.Add(call.Groups["path"].Index);
                var method = call.Groups["method"].Value;
                var path = Normalise(call.Groups["path"].Value);
                if (Skip(path)) continue;
                calls.Add($"{method} {path}");
                foreach (var surface in surfaces.Where(s => !s.Operations.Any(o => o.Method == method && Matches(path, o.Path))))
                {
                    problems.Add($"{name}: {method} {path} is not a documented operation ({surface.Label})");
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
                foreach (var surface in surfaces.Where(s => !s.Operations.Any(o => Matches(path, o.Path))))
                {
                    problems.Add($"{name}: {path} is not a documented path ({surface.Label})");
                }
            }
        }
        Assert.True(problems.Count == 0, $"{problems.Count} calls of the screens go to routes the API description lacks:\n" + string.Join("\n", problems.Distinct().Take(60)));
        Assert.True(files >= Ratchet.Min("rules.screenSourceFilesScanned"), $"{files} screen source files scanned");
        Assert.True(calls.Count >= Ratchet.Min("rules.screenApiCallsChecked"), $"{calls.Count} distinct screen calls checked");
    }

    /// <summary>
    /// The operator console's routes as its own process maps them (OperatorConsoleHost, built in memory over the gate's
    /// services): each method and route, without the catch-all that answers unknown API paths 404 and the page shell.
    /// </summary>
    private async Task<List<(string Method, string Path)>> OperatorConsoleOperationsAsync()
    {
        await using var app = OperatorConsoleHost.Build(fixture.Env.Factory.Services, b => b.WebHost.UseTestServer());
        var routes = new List<(string Method, string Path)>();
        foreach (var endpoint in OperatorConsoleHost.Endpoints(app))
        {
            var pattern = endpoint.RoutePattern;
            if (pattern.RawText is not { } raw || !raw.StartsWith("/api/", StringComparison.Ordinal) || pattern.Parameters.Any(p => p.IsCatchAll)) continue;
            foreach (var method in endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [])
            {
                routes.Add((method.ToUpperInvariant(), raw));
            }
        }
        return routes;
    }

    /// <summary>
    /// The web source files a page's entry loads: its relative imports (static, dynamic and re-exports) and Vite's
    /// import.meta.glob patterns, followed file by file.
    /// </summary>
    internal static HashSet<string> Reachable(string entry, IReadOnlyCollection<string> sources)
    {
        var known = new HashSet<string>(sources, StringComparer.Ordinal) { entry };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>([entry]);
        while (queue.TryDequeue(out var file))
        {
            if (!seen.Add(file) || !File.Exists(file)) continue;
            var text = File.ReadAllText(file);
            var folder = System.IO.Path.GetDirectoryName(file)!;
            foreach (Match import in RelativeImport().Matches(text))
            {
                var target = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, import.Groups["spec"].Value));
                foreach (var candidate in new[] { target, target + ".ts", target + ".tsx", System.IO.Path.Combine(target, "index.ts"), System.IO.Path.Combine(target, "index.tsx") })
                {
                    if (known.Contains(candidate))
                    {
                        queue.Enqueue(candidate);
                        break;
                    }
                }
            }
            foreach (Match glob in GlobImport().Matches(text))
            {
                var pattern = new Regex("^" + Regex.Escape(System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, glob.Groups["spec"].Value)))
                    .Replace(@"\*", "[^/]*").Replace(@"\{", "(").Replace("}", ")").Replace(",", "|") + "$");
                foreach (var candidate in known.Where(k => pattern.IsMatch(k)))
                {
                    queue.Enqueue(candidate);
                }
            }
        }
        return seen;
    }

    [Fact]
    public void The_import_graph_follows_imports_lazy_imports_and_globs()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "erp-screen-graph-" + Guid.NewGuid().ToString("N"));
        try
        {
            void Write(string relative, string text)
            {
                var path = System.IO.Path.Combine(root, relative);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text);
            }
            Write("main.tsx", "import { A } from \"./a\";\nimport \"./styles.css\";\nconst B = lazy(() => import(\"./lazy/b\"));");
            Write("a.ts", "export * from './shared';");
            Write("shared/index.ts", "const m = import.meta.glob(\"../modules/*/routes.{ts,tsx}\", { eager: true });");
            Write("lazy/b.tsx", "");
            Write("modules/x/routes.tsx", "");
            Write("modules/y/routes.ts", "");
            Write("modules/y/other.ts", "");
            Write("orphan.ts", "");
            var sources = Directory.EnumerateFiles(root, "*.ts*", SearchOption.AllDirectories).ToList();
            var reached = Reachable(System.IO.Path.Combine(root, "main.tsx"), sources).Select(f => System.IO.Path.GetRelativePath(root, f)).Order(StringComparer.Ordinal);
            Assert.Equal(["a.ts", "lazy/b.tsx", "main.tsx", "modules/x/routes.tsx", "modules/y/routes.ts", "shared/index.ts"], reached);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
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

    /// <summary>A relative module specifier: <c>from "./x"</c>, <c>import "./x"</c>, <c>import("./x")</c>.</summary>
    [GeneratedRegex(@"\b(?:from|import)\s*\(?\s*[""'](?<spec>\.{1,2}/[^""']+)[""']")]
    private static partial Regex RelativeImport();

    /// <summary>Vite's <c>import.meta.glob("../modules/*/routes.tsx")</c> (the first pattern given).</summary>
    [GeneratedRegex(@"import\.meta\.glob(?:<[^()]*?>)?\(\s*[""'](?<spec>\.{1,2}/[^""']+)[""']")]
    private static partial Regex GlobImport();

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
