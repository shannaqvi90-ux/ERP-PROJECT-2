using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Erp.Gates.Tests.Infrastructure;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Gates.Tests.G1;

/// <summary>Its own environment: the attack writes to tenant A.</summary>
public sealed class G1AttackFixture : IAsyncLifetime
{
    public ErpTestEnvironment Env { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        SqlTrace.EnsureStarted();
        Env = await ErpTestEnvironment.StartGateAsync();
        await GatePreparation.PrepareAsync(Env);
    }

    public async ValueTask DisposeAsync() => await Env.DisposeAsync();
}

/// <summary>
/// G1, HTTP layer. Signed in as tenant A (cookie and bearer token), as a tenant A user without
/// roles, and anonymously, the attacker calls every endpoint the running app exposes with every
/// kind of tenant B identifier in the route, tenant-switch headers, query string and body, then
/// sends every one of tenant B's real values (ids, e-mails, codes, names, hashes) through every
/// documented route, query and body parameter. No response may contain any tenant B identifier,
/// value or canary; a GET may not answer differently for a tenant B value than for a value that
/// exists nowhere; no response may be a server error; no tenant B row may change; and the
/// reviewed cross-tenant lookups may run only from their reviewed callers. Exports, jobs and
/// files are attacked by the probes their modules register. Throughout, tenant B uses the same
/// process (<see cref="TenantActivity"/>): before, between and concurrently with the attack, so
/// a leak through process-wide state (static fields, singletons, caches) is caught in both
/// directions.
/// </summary>
[Collection(HttpAttackCollection.Name)]
public sealed class G1HttpIsolationTests
{
    /// <summary>
    /// The verdict on the whole attack, which ./erp verify runs in <see cref="AttackShard.GateCount"/>
    /// test processes side by side (<see cref="G1HttpIsolationShardTests"/>, one share each, each in
    /// an environment of its own): every share ran, the shares together are every endpoint, nothing was
    /// found in any share, and the shares' numbers added up reach every ratchet minimum
    /// (<see cref="HttpAttackJudge"/>). Run by a plain <c>dotnet test</c> (no
    /// <see cref="HttpAttackShards.DirectoryVariable"/>), a share nobody has run yet runs here.
    /// </summary>
    [Fact]
    [Trait("Judge", "http-attack")]
    public async Task Tenant_A_cannot_reach_tenant_B_through_any_endpoint()
    {
        var (results, missing) = await HttpAttackShards.AllAsync();
        foreach (var result in results)
        {
            TestContext.Current.TestOutputHelper?.WriteLine($"Share {result.Index + 1} of {result.Count}:");
            foreach (var phase in result.Phases)
            {
                TestContext.Current.TestOutputHelper?.WriteLine(phase);
            }
        }
        var counted = (string name) => results.Sum(r => r.Counters.GetValueOrDefault(name));
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{results.Count} shares: {counted(nameof(IsolationReport.EndpointsAttacked))} endpoints, {counted(nameof(IsolationReport.Requests))} requests, " +
            $"{counted(nameof(IsolationReport.ParameterAttacks))} parameter attacks, {counted(nameof(IsolationReport.BodyValueAttacks))} body value attacks, " +
            $"{counted(nameof(IsolationReport.DifferentialChecks))} differential checks, {counted(nameof(IsolationReport.TracedLookups))} traced lookups, " +
            $"{counted(nameof(IsolationReport.VictimRequests))} tenant B requests ({counted(nameof(IsolationReport.VictimConcurrentRequests))} concurrent with the attack)");
        var failures = HttpAttackJudge.Failures(results, missing);
        Assert.True(failures.Count == 0, $"{failures.Count} isolation checks failed:\n\n" + string.Join("\n\n", failures));
    }
}

/// <summary>
/// One share of the G1 HTTP attack each (<see cref="AttackShard"/>): tenant A attacks the share's
/// endpoints in an environment of its own, tenant B uses every endpoint beside it. ./erp verify runs
/// each share in a test process of its own (filter on the trait) and
/// <see cref="G1HttpIsolationTests"/> judges them together. A share's own test fails on anything its
/// attack found.
/// </summary>
[Collection(HttpAttackCollection.Name)]
public sealed class G1HttpIsolationShardTests
{
    [Fact]
    [Trait("Shard", "0")]
    public Task Tenant_A_attacks_its_first_share_of_the_endpoints() => RunAsync(0);

    [Fact]
    [Trait("Shard", "1")]
    public Task Tenant_A_attacks_its_second_share_of_the_endpoints() => RunAsync(1);

    [Fact]
    [Trait("Shard", "2")]
    public Task Tenant_A_attacks_its_third_share_of_the_endpoints() => RunAsync(2);

    [Fact]
    [Trait("Shard", "3")]
    public Task Tenant_A_attacks_its_fourth_share_of_the_endpoints() => RunAsync(3);

    private static async Task RunAsync(int index)
    {
        Assert.Equal(AttackShard.GateCount, 4);
        var result = await HttpAttackShards.RunAsync(index);
        var failures = HttpAttackJudge.ShareFailures([result]);
        Assert.True(failures.Count == 0, $"{failures.Count} isolation checks failed in share {index + 1} of {AttackShard.GateCount}:\n\n" + string.Join("\n\n", failures));
    }
}

/// <summary>The shares and the judge of the HTTP attack share one process's statics (the SQL trace,
/// the app's own static state) when a plain <c>dotnet test</c> runs them in one process: they take
/// turns. ./erp verify gives each share a process of its own.</summary>
[CollectionDefinition(Name)]
public sealed class HttpAttackCollection
{
    public const string Name = "G1 HTTP attack shares (one process's statics)";
}

/// <summary>
/// The G1 HTTP attack, reusable so the gate's self-tests can prove it catches planted leaks.
/// </summary>
public static partial class IsolationAttack
{
    private const int VictimIdsPerTable = 5;

    /// <summary>Query names tried on every endpoint whether documented or not.</summary>
    private static readonly string[] GuessedQueryNames =
        ["tenantId", "tenant", "tenant_id", "companyId", "id", "userId", "search", "workspace", "email", "code", "name", "q", "filter"];

    /// <param name="sortedLists">Lists whose answers are also judged sorted (default: every list).
    /// The gate's self-test judges the planted lists only: the product's lists are judged sorted
    /// by the gate itself, and doing it again in the self-test's environment cost about a quarter of
    /// an hour of the verify's longest process.</param>
    /// <param name="only">The endpoints attacked and used by tenant B (default: every endpoint the
    /// app exposes, which is what the gate runs). The gate's self-test passes the planted module's
    /// endpoints: every phase, check and judgement runs exactly as in the gate, on the surface the
    /// plants are on, while the product's own surface is attacked by the gate itself in the same
    /// verify (round 13: the self-test's second full attack of the product was the verify's single
    /// largest use of processor time). The registered lists, probes and list answers follow the
    /// endpoints in scope.</param>
    /// <param name="beforeEachListRun">Called before each of the four runs of the list answers
    /// (phase 2c). The gate's self-test clears the planted list memories there: a memory filled by
    /// one run is not new to the next, and a direction whose queries were all sent by the run before
    /// could not show the plant (p12 round 1: the planted sorted-search total went unreported in
    /// one direction in three verifies). The gate itself passes nothing.</param>
    public static async Task<IsolationReport> RunAsync(ErpTestEnvironment Env, Func<Erp.Kernel.Lists.ListDefinition, bool>? sortedLists = null,
        Func<ApiEndpoint, bool>? only = null, Action? beforeEachListRun = null, AttackShard? shard = null)
    {
        SqlTrace.EnsureStarted();
        // Environment variables are process-wide state outside any field (critic p00 round 4: the
        // process-state inventory reflects over fields only); nothing a request does may change them.
        var environmentBefore = EnvironmentVariables();
        var traceMark = SqlTrace.Mark;
        var traceSnapshot = SqlTrace.Snapshot();
        var a = Env.TenantA;
        var b = Env.TenantB;

        using var anonymousForDocs = Env.CreateClient();
        var openApi = await OpenApiDocument.LoadAsync(anonymousForDocs);
        // Every endpoint in the attack's scope: tenant B uses all of them in every shard (what the
        // process holds when tenant A attacks is the same whatever the shard). Tenant A attacks the
        // endpoints of its shard (all of them when the attack is not sharded).
        var allEndpoints = EndpointInventory.From(Env.Factory.Services).Where(e => only?.Invoke(e) ?? true).ToList();
        var endpoints = allEndpoints.Where(e => shard?.Owns(e) ?? true).ToList();
        Assert.True(endpoints.Count > 0, "no endpoint in the attack's scope");
        bool ListInScope(Erp.Kernel.Lists.ListDefinition list) => (only is null && shard is null) || endpoints.Any(e => e.Method == "GET" && e.Pattern == list.Endpoint);

        // Tenant B uses the product first: every write on its own records, then (below) every
        // read, so its data sits in whatever process-wide state the app keeps before A attacks.
        var own = await TenantSnapshot.TakeAsync(Env, a.Id, null, a.Code);
        var examples = openApi.ExampleValues();
        var ownValues = await VictimValues.ReadAsync(Env, own, b.Id, examples);
        var activity = await TenantActivity.StartAsync(Env, b, allEndpoints, openApi);
        activity.Watch(new MarkerSet(own, ownValues));
        await activity.WriteAsync(await TenantSnapshot.TakeAsync(Env, b.Id, b.Canary, b.Code));

        var victim = await TenantSnapshot.TakeAsync(Env, b.Id, b.Canary, b.Code);
        Assert.True(victim.Markers.Count > 10, "The victim tenant has too little data to attack.");
        var values = await VictimValues.ReadAsync(Env, victim, a.Id, examples);
        Assert.True(values.Strings.Count > 10, "The victim tenant has too few distinct text values to attack.");
        var victimIdTexts = values.Ids.Select(i => i.ToString()).ToList();
        await activity.ReadAsync(victim, values, "tenant B reads before the attack");
        // Tenant B keeps writing its own records during the attack (right before and after each
        // write tenant A sends); only changes between tenant B's own writes count as the attack's.
        activity.TrackChangesFrom(victim);

        // Everything reachable from the app's singletons and static fields, before tenant A
        // attacks; compared with the same after the attack (state that changes under traffic).
        var (stateRoots, productAssemblies) = ProcessState.LiveRoots(Env.Factory);
        var stateBefore = ReachableState.Fingerprint(stateRoots, productAssemblies);

        // The administrator first, its bearer token second and the anonymous caller last (the
        // phases below pick them by position). The Arabic side (critic p04 round 4): an
        // administrator and an anonymous caller whose every request runs in Arabic (with
        // Arabic-Indic digits), so the Arabic branch of every handler is attacked too.
        var attackers = new List<Attacker>
        {
            new("tenant A administrator (cookie)", () => Env.SignInAsync(Env.Email(a, "admin"))),
            new("tenant A administrator (bearer)", () => Env.SignInWithTokenAsync(Env.Email(a, "admin"))),
            new("tenant A administrator in Arabic (cookie)", () => ArabicSession.SignInAsync(Env, a), arabic: true),
            new("tenant A user without roles", () => Env.SignInAsync(Env.Email(a, "noaccess"))),
            new("anonymous in Arabic", () => Task.FromResult(ArabicSession.Anonymous(Env)), anonymous: true, arabic: true),
            new("anonymous", () => Task.FromResult(Env.CreateClient()), anonymous: true),
        };
        var arabicAdmin = attackers.Single(x => x.Arabic && !x.Anonymous);
        var arabicAnonymous = attackers.Single(x => x.Arabic && x.Anonymous);
        var arabicBlind = new List<string>();
        async Task KeepArabicAsync(string phase)
        {
            await arabicAdmin.KeepArabicAsync();
            await activity.EnsureArabicAsync(phase);
            if (!await ArabicSession.IsArabicAsync(arabicAdmin.Client))
            {
                arabicBlind.Add($"{phase}: {arabicAdmin.Name} no longer answers in Arabic with Arabic-Indic digits");
            }
        }
        foreach (var attacker in attackers)
        {
            await attacker.ConnectAsync();
        }

        var state = new AttackState(victim, values);
        var phases = new List<string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        void Phase(string name)
        {
            phases.Add($"{name}: {state.Requests} requests so far ({attackers.Where(x => x.Arabic).Sum(x => x.Requests)} by tenant A's Arabic sessions; " +
                       $"tenant B {activity.Requests}, {activity.ArabicRequests} in Arabic), {clock.Elapsed.TotalSeconds:F1} s");
        }

        var victimRouteValues = victim.IdsByTable.Values.SelectMany(ids => ids.Take(VictimIdsPerTable))
            .Append(b.Id).Distinct().Select(id => id.ToString())
            .Append(b.Code)
            .ToList();
        var ownRouteValues = own.IdsByTable.Values.Select(ids => ids.FirstOrDefault()).Where(id => id != Guid.Empty)
            .Select(id => id.ToString()).ToList();

        var attacked = new HashSet<string>();
        var counter = 0;

        // Phase 1: tenant B ids in routes; tenant-switch headers; guessed query names; uuid body fields.
        // Every value tenant B itself put in a route (its own ids that answered and the records it
        // created) is replayed in every route as well, and tenant B opens each GET route with every
        // value tenant A is about to send right before A sends it: a handler that keeps answers per
        // id without the tenant (critic p03 round 1, plants T1 and T2) then hands tenant A exactly
        // the answer tenant B left there, and the body is judged for tenant B's markers.
        var replayed = 0;
        // Tenant B's ids as text, made once (a request used to make them again: 1,000 ids a request).
        var victimAllIds = victim.AllIds.Select(i => i.ToString()).ToList();
        var victimClass = RouteValueClasses.ClassifierFor(victim.IdsByTable, b.Id, b.Code);
        var ownRouteSet = ownRouteValues.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Tenant A's own ids (one per table) are each a class of their own.
        string routeClass(string value) => ownRouteSet.Contains(value) ? "own " + value : victimClass(value);
        foreach (var endpoint in endpoints)
        {
            await activity.TouchAsync(endpoint, victim, "tenant B reads right before A attacks this endpoint");
            // The values tenant B used itself beyond the five of each table sent anyway: the first,
            // middle and last of each class (see RouteValueClasses). Tenant B opens every value
            // tenant A sends right before it does (TouchEvery below), so what a per-id cache holds
            // for each value A sends is B's whatever the value is; the hundreds of further ids of
            // one table (about a thousand a route) added nothing the three of its class do not.
            var bRouteValues = endpoint.RouteParameters.Count == 0
                ? []
                : RouteValueClasses.Representatives(
                    activity.RouteValues.Where(v => !victimRouteValues.Contains(v, StringComparer.OrdinalIgnoreCase)).ToList(), routeClass);
            replayed += bRouteValues.Count;
            var attackValues = victimRouteValues.Concat(bRouteValues).ToList();
            var representativeValues = endpoint.RouteParameters.Count == 0
                ? []
                : RouteValueClasses.Representatives(attackValues.Concat(endpoint.HasBody ? ownRouteValues : []).Distinct().ToList(), routeClass);
            // Tenant A's Arabic session sends the representative values only (below), so those are
            // the ones tenant B's Arabic session opens first.
            await activity.TouchEveryAsync(endpoint, attackValues, "tenant B opens the route with every value A is about to send", arabicValues: representativeValues);
            var paths = endpoint.RouteParameters.Count == 0
                ? [endpoint.Path(_ => "")]
                : attackValues.Concat(endpoint.HasBody ? ownRouteValues : [])
                    .Select(value => endpoint.Path(_ => value)).Distinct().ToList();
            // The administrator's cookie session sends every path plainly. The other requests
            // (tenant-switch headers and query, the bearer token, the callers that are refused, the
            // Arabic sessions) send the route values that stand for their classes (see
            // RouteValueClasses): which credential carries the session, which header or query
            // carries a switch, and which caller is refused, does not depend on which row of a
            // table the route names (the session is resolved before the route is handled).
            var representativePaths = endpoint.RouteParameters.Count == 0
                ? paths.ToHashSet()
                : representativeValues.Select(value => endpoint.Path(_ => value)).ToHashSet();
            var bodySchema = endpoint.HasBody ? openApi.RequestSchema(endpoint.Method, endpoint.Pattern) : null;
            var signIn = endpoint.Name == "auth.signIn";

            // Every request of the endpoint is built first (in the same order and with the same
            // values as one after another), then sent four at a time, all of them after tenant B's
            // touches above and before those below. Signing in and out change the attackers' own
            // sessions, so those two endpoints send one request at a time.
            var batch = new List<(Attacker Attacker, HttpRequestMessage Request, string Label)>();
            foreach (var path in paths)
            {
                foreach (var variant in Enum.GetValues<Variant>())
                {
                    foreach (var attacker in attackers)
                    {
                        // The anonymous Arabic caller reaches a permissioned handler's Arabic
                        // refusal only, which is the same for every value: sent once per endpoint.
                        if (attacker == arabicAnonymous && !endpoint.IsAnonymous && (variant != Variant.Plain || path != paths[0]))
                        {
                            continue;
                        }
                        // The Arabic sessions send every path plainly. Tenant-switch headers and
                        // query names are about where the tenant comes from, not the language: the
                        // English sessions send them here and the switch phase (1b) sends every one
                        // the app reads, so the Arabic copies only cost processor time (the verify
                        // budget, verify.cpuSeconds).
                        if (attacker.Arabic && variant != Variant.Plain)
                        {
                            continue;
                        }
                        if (!(variant == Variant.Plain && attacker == attackers[0]) && !representativePaths.Contains(path))
                        {
                            continue;
                        }
                        batch.Add((attacker, BuildRequest(endpoint, path, variant, bodySchema, openApi, victimAllIds, b, signIn, ref counter), $"{path} [{variant}]"));
                    }
                }
            }
            var together = endpoint.Name is "auth.signIn" or "auth.signOut" ? 1 : AttackParallelism.Requests;
            await Parallel.ForEachAsync(batch, new ParallelOptions { MaxDegreeOfParallelism = together }, async (item, _) =>
            {
                using var request = item.Request;
                await state.SendAsync(item.Attacker, endpoint, request, item.Label);
            });
            attacked.Add(endpoint.Key);
            if (endpoint.Method != "GET")
            {
                await KeepArabicAsync($"after A attacked {endpoint.Key}");
            }
            await activity.TouchAsync(endpoint, victim, "tenant B reads right after A attacked this endpoint");
            if (endpoint.Method != "GET")
            {
                await activity.ReadRoundAsync(victim, $"tenant B reads after A's {endpoint.Key}");
            }
        }

        Phase("routes, tenant headers and guessed queries");

        // Phase 1b: the tenant can come only from the session. Tenant B's id and code go, one input
        // at a time, into every header, query parameter and cookie the running app was seen to
        // read (and every header name the source names), and into every uuid field of every body.
        var switchInputs = await TenantSwitchPhaseAsync(Env, endpoints, openApi, attackers, state, own, ownRouteValues, b, activity, victim);
        Phase($"tenant switch inputs: {switchInputs.Headers.Count} headers, {switchInputs.Queries.Count} query names, {switchInputs.Cookies.Count} cookies, {switchInputs.BodyNames.Count} body names");

        // Phase 1c: write after write. State a write leaves behind (a variable captured by the
        // endpoint's lambda, a field of a singleton, a cache filled on save) reaches whoever writes
        // next. For every endpoint that changes data, tenant B makes a valid write on its own
        // records immediately before each valid write tenant A makes on its own records (cookie and
        // bearer), and again right after; tenant A then reads everything, and so does tenant B
        // after tenant A's next write. Both tenants' writes must succeed, so every handler runs to
        // the end, and every answer (body and every header) is judged for the other tenant's markers.
        var pairs = await WritePairsPhaseAsync(Env, allEndpoints, openApi, activity, victim, values, e => shard?.Owns(e) ?? true, prime: shard is not null);
        Phase($"write after write: {pairs.Pairs} pairs over {pairs.Endpoints} endpoints, {pairs.VariantPairs} pairs with {pairs.EnumValuesAttacked?.Count ?? 0} documented values, {pairs.AttackerRequests} tenant A requests");

        // Phase 1d: every shape of every answer. A GET whose API document enumerates how it answers
        // (a format, a language, digits, a disposition, a grouping) may keep each shape apart from
        // the others: a printed PDF or an exported workbook kept by its download name (critic p06
        // round 1, plant L2), which no phase above ever fills from tenant B, because tenant B never
        // asked for a PDF. Tenant B asks for every shape on its own records first; tenant A then asks
        // for the same shapes on its own records, with and without a query of its own, while tenant
        // B keeps asking; then tenant B asks once more. Every answer is judged both ways.
        var shapes = await AnswerShapesPhaseAsync(endpoints, openApi, admin: attackers[0], state, own, victim, activity);
        Phase($"answer shapes: {shapes.Endpoints} endpoints, {shapes.Shapes} shapes ({shapes.DocumentedValues} documented values, {shapes.CombinedRows} rows of them together), {shapes.VictimRequests} tenant B and {shapes.AttackerRequests} tenant A requests ({shapes.Replays} of them tenant B's own requests as sent)");

        // Exports, imports, jobs and files: every surface kind in use needs a probe, and every
        // probe runs with tenant B's identifiers and values.
        var catalog = Env.Factory.Services.GetRequiredService<ModuleCatalog>();
        var probeKinds = new HashSet<SurfaceKind>();
        var probesRun = 0;
        await using (var scope = Env.Factory.Services.CreateAsyncScope())
        {
            var probeNumber = -1;
            foreach (var probeType in catalog.Modules.SelectMany(m => m.IsolationProbes))
            {
                var probe = (IIsolationProbe)scope.ServiceProvider.GetRequiredService(probeType);
                // A scoped attack runs the probes of the surface kinds its endpoints have (the gate,
                // unscoped, runs every probe and fails on a surface kind without one).
                if (only is not null && !allEndpoints.Any(e => e.Surface == probe.Kind))
                {
                    continue;
                }
                probeKinds.Add(probe.Kind);
                // A shard runs every probe whose number falls to it (each probe runs in exactly one
                // shard); the surface kinds every registered probe covers count in every shard.
                probeNumber++;
                if (shard is not null && probeNumber % shard.Count != shard.Index)
                {
                    continue;
                }
                // Tenant B's administrator goes with the probe: it uses the surface on its own
                // records right before tenant A does (prints and exports every report and list).
                var result = await probe.RunAsync(new IsolationProbeContext(attackers[0].Client, a.Id, b.Id, victim.AllIds.ToList(),
                    victim.Markers.Concat(values.Strings).Distinct().ToList(), activity.AdminClient), CancellationToken.None);
                state.Requests += result.Attempts;
                probesRun++;
                // Attempts the probe could not make or that got no answer fail the gate (as server
                // errors do), and what it did observe is still judged below.
                foreach (var failure in result.Failures)
                {
                    state.ServerErrors.Add($"probe {probe.Name}: no answer: {failure}");
                }
                foreach (var raw in result.Observed)
                {
                    // A probe may hand over a whole body as "body:<media type>;base64,<data>"; it is
                    // decoded like any response (PDF text, spreadsheet cells), not searched as bytes.
                    var observed = ObservedBody.Decode(raw);
                    if (state.FindMarker(observed, []) is { } marker)
                    {
                        state.Leaks.Add($"probe {probe.Name}: observed tenant B marker {marker}");
                    }
                }
            }
        }
        var uncovered = allEndpoints.Where(e => e.Surface != SurfaceKind.Data && !probeKinds.Contains(e.Surface))
            .Select(e => $"{e.Key} ({e.Surface})").ToList();

        // Phase 2: every tenant B value through every documented (and guessed) query parameter and
        // every route parameter. Each GET is also sent with a value that exists nowhere; the two
        // answers must not differ (no existence oracle).
        // Requests run four at a time: first every GET (pairs with their controls), then every
        // other method, so no write can change a list between a GET and its control.
        var admin = attackers[0];
        var anonymous = attackers[^1];
        // Read now, after the earlier phases' writes: tenant A's records now hold some published
        // values (an emirate), and a control must be a value no tenant holds when it is sent.
        state.UnheldPublished = await UnheldPublishedValuesAsync(Env, endpoints.SelectMany(e => openApi.Parameters(e.Method, e.Pattern)));
        // Tenant B's values tenant A now holds itself, written by the earlier phases' valid
        // requests (a branch in B's emirate): A's answer for them shows A's own records, so it is
        // judged for B's markers but not compared with a value that exists nowhere.
        state.AttackerHeld = await HeldByAsync(Env, a.Id, values.Strings);
        state.AttackerHolds = marker => AttackerRows.HoldsAsync(Env, a.Id, marker).GetAwaiter().GetResult();
        state.Corpus = await ControlCorpus.ReadAsync(Env, a.Id);
        Assert.True(state.Corpus.Characters > 0, "The attacker's own data could not be read, so controls would not be checked against it.");
        var work = new List<(bool Get, Func<Task> Run)>();
        foreach (var endpoint in endpoints)
        {
            // The attacker that reaches the handler: the administrator for permissioned endpoints;
            // for anonymous ones both on GET and the anonymous caller otherwise (a signed-in
            // caller would sign itself out; phase 1 already sends them signed in).
            var reachable = !endpoint.IsAnonymous ? new[] { admin } : endpoint.Method == "GET" ? [admin, anonymous] : [anonymous];
            var documented = openApi.Parameters(endpoint.Method, endpoint.Pattern);
            var catchAll = endpoint.Pattern.Contains("{*", StringComparison.Ordinal);
            var queries = documented.Where(p => p.In == "query").Select(p => (Parameter: p, Values: ValuesFor(p, values).ToList())).ToList();
            if (!catchAll)
            {
                // Names the app does not document still reach a handler that reads the raw query.
                foreach (var guess in GuessedQueryNames.Where(g => queries.All(q => q.Parameter.Name != g)))
                {
                    queries.Add((new ApiParameter(guess, "query", "string", null), values.Probe.ToList()));
                }
            }
            var ownRoute = endpoint.RouteParameters.Count == 0 ? "" : await PickOwnRouteValueAsync(admin, endpoint, ownRouteValues);
            var basePath = endpoint.Path(_ => ownRoute);
            var bodySchema = endpoint.HasBody ? openApi.RequestSchema(endpoint.Method, endpoint.Pattern) : null;
            var get = endpoint.Method == "GET";
            // The Arabic side: every GET once more in Arabic (the administrator, and the anonymous
            // caller where it reaches the handler), with a cross-section of tenant B's values in
            // every parameter (TenantActivity.ArabicValuesFor), each compared with a value that
            // exists nowhere like the English attack.
            var arabicReachable = !get ? [] : !endpoint.IsAnonymous ? new[] { arabicAdmin } : [arabicAdmin, arabicAnonymous];

            foreach (var (parameter, parameterValues) in queries)
            {
                foreach (var value in parameterValues)
                {
                    foreach (var attacker in reachable)
                    {
                        var n = counter++;
                        string UriFor(string v) => basePath + "?" + Uri.EscapeDataString(parameter.Name) + "=" + Uri.EscapeDataString(v);
                        work.Add((get, () => state.ParameterAttackAsync(attacker, endpoint, value, parameter, UriFor, bodySchema, openApi, b, n, basePath)));
                    }
                }
                foreach (var value in TenantActivity.ArabicValuesFor(parameter, values, published: false))
                {
                    foreach (var attacker in arabicReachable)
                    {
                        var n = counter++;
                        string UriFor(string v) => basePath + "?" + Uri.EscapeDataString(parameter.Name) + "=" + Uri.EscapeDataString(v);
                        work.Add((get, () => state.ParameterAttackAsync(attacker, endpoint, value, parameter, UriFor, bodySchema, openApi, b, n, basePath)));
                    }
                }
            }

            foreach (var routeParameter in endpoint.RouteParameters)
            {
                var documentedRoute = documented.FirstOrDefault(p => p.In == "path" && p.Name == routeParameter)
                                      ?? new ApiParameter(routeParameter, "path", "string", null);
                var routeValues = catchAll
                    ? values.Probe
                    : documentedRoute.Format == "uuid"
                        ? victim.IdsByTable.Values.SelectMany(ids => RouteValueClasses.Representatives(ids.Take(10).Select(i => i.ToString()).ToList(), _ => "table").Select(Guid.Parse)).Append(b.Id).Select(i => i.ToString())
                            .Concat(CreatedRouteValues(activity.RouteValues, victim, victimClass)).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                        : values.All.ToList();
                foreach (var value in routeValues)
                {
                    foreach (var attacker in reachable)
                    {
                        var n = counter++;
                        string UriFor(string v) => endpoint.Path(name => name == routeParameter ? v : ownRoute);
                        work.Add((get, () => state.ParameterAttackAsync(attacker, endpoint, value, documentedRoute, UriFor, bodySchema, openApi, b, n, basePath)));
                    }
                }
                // Every route value tenant B used itself was already sent in Arabic in every route
                // (phase 1); here the sampled ids, each with its control value.
                var arabicRouteValues = catchAll || documentedRoute.Format != "uuid"
                    ? values.Probe
                    : values.IdSample.Select(i => i.ToString()).ToList();
                foreach (var value in arabicRouteValues)
                {
                    foreach (var attacker in arabicReachable)
                    {
                        var n = counter++;
                        string UriFor(string v) => endpoint.Path(name => name == routeParameter ? v : ownRoute);
                        work.Add((get, () => state.ParameterAttackAsync(attacker, endpoint, value, documentedRoute, UriFor, bodySchema, openApi, b, n, basePath)));
                    }
                }
            }
        }
        // From here tenant B keeps reading in the background while A's requests run.
        using var concurrent = new CancellationTokenSource();
        var concurrentReader = Task.Run(() => activity.RunConcurrentlyAsync(victim, concurrent.Token));
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = AttackParallelism.Requests };
        await Parallel.ForEachAsync(work.Where(w => w.Get), parallel, async (item, _) => await item.Run());
        await Parallel.ForEachAsync(work.Where(w => !w.Get), parallel, async (item, _) => await item.Run());

        Phase($"tenant B values in route and query parameters (controls checked against {state.Corpus.Characters} characters of tenant A's data, {state.Corpus.Fallbacks} longer than their value)");

        // Phase 2b: every registered list through its query contract, with tenant B's values inside
        // filter expressions (each compared with a value that exists nowhere), grouped and sorted
        // by every column that allows it, and paged from cursors forged with tenant B's ids and
        // values. The list framework builds SQL from these, so it is attacked list by list, not
        // only through the raw parameters above.
        var listWork = new List<Func<Task>>();
        var listsAttacked = 0;
        foreach (var binding in catalog.ListBindings.Where(l => ListInScope(l.Definition)))
        {
            var list = binding.Definition;
            var listEndpoint = endpoints.SingleOrDefault(e => e.Method == "GET" && e.Pattern == list.Endpoint);
            Assert.True(listEndpoint is not null, $"list '{list.Key}': no GET {list.Endpoint} to attack");
            listsAttacked++;
            var filterParameter = new ApiParameter("filter", "query", "string", null);
            foreach (var column in list.Columns.Where(c => c.Filterable))
            {
                var (candidates, operators) = column.Type switch
                {
                    // The text values of one table column are one class (RouteValueClasses): its first,
                    // middle and last value stand for the eight read from the column.
                    Erp.Kernel.Lists.ListColumnType.Text => (RouteValueClasses.Representatives(values.Strings, v => values.StringClasses.GetValueOrDefault(v, "other")),
                        new[] { "eq", "contains", "startswith", "endswith", "ne", "in" }),
                    Erp.Kernel.Lists.ListColumnType.Reference => (values.IdSample.Select(i => i.ToString()).ToList(), new[] { "eq", "ne" }),
                    _ => ((IReadOnlyList<string>)[], Array.Empty<string>()),
                };
                foreach (var value in candidates)
                {
                    foreach (var op in operators)
                    {
                        var n = counter++;
                        string UriFor(string v) => list.Endpoint + "?take=200&filter=" + Uri.EscapeDataString(op == "in"
                            ? $"{column.Key} in ({Erp.Kernel.Lists.ListFilterText.Quote(v)}, 'zz-none')"
                            : $"{column.Key} {op} {Erp.Kernel.Lists.ListFilterText.Quote(v)}");
                        listWork.Add(() => state.ParameterAttackAsync(admin, listEndpoint!, value, filterParameter, UriFor, null, openApi, b, n));
                    }
                }
                if (column.Type == Erp.Kernel.Lists.ListColumnType.Reference)
                {
                    // Every sampled id, in as few "in" filters as the filter's length and value
                    // limits allow (one table more in the victim made a single filter too long).
                    var chunk = new List<string>();
                    void Flush()
                    {
                        if (chunk.Count == 0) return;
                        var ids = string.Join(", ", chunk);
                        listWork.Add(() => SendListAsync(state, admin, listEndpoint!, $"{list.Endpoint}?take=200&filter={Uri.EscapeDataString($"{column.Key} in ({ids})")}"));
                        chunk = [];
                    }
                    foreach (var quoted in values.IdSample.Select(i => Erp.Kernel.Lists.ListFilterText.Quote(i.ToString())))
                    {
                        if (chunk.Count + 1 > Erp.Kernel.Lists.ListFilter.MaxInValues ||
                            $"{column.Key} in ({string.Join(", ", chunk.Append(quoted))})".Length > Erp.Kernel.Lists.ListFilter.MaxLength)
                        {
                            Flush();
                        }
                        chunk.Add(quoted);
                    }
                    Flush();
                }
            }
            foreach (var column in list.Columns.Where(c => c.Groupable))
            {
                listWork.Add(() => SendListAsync(state, admin, listEndpoint!, $"{list.Endpoint}?take=200&groupBy={column.Key}"));
            }
            foreach (var column in list.Columns.Where(c => c.Sortable))
            {
                foreach (var direction in new[] { "", "-" })
                {
                    var sort = direction + column.Key;
                    listWork.Add(() => SendListAsync(state, admin, listEndpoint!, $"{list.Endpoint}?take=200&sort={Uri.EscapeDataString(sort)}"));
                    var bound = binding.Columns.Single(c => c.Key == column.Key);
                    var forged = ForgedCursorValues(bound.ValueType, values).Take(12).ToList();
                    foreach (var forgedValue in forged)
                    {
                        foreach (var id in values.IdSample.Take(6))
                        {
                            var cursor = ForgeCursor(sort, forgedValue, id);
                            listWork.Add(() => SendListAsync(state, admin, listEndpoint!, $"{list.Endpoint}?take=200&sort={Uri.EscapeDataString(sort)}&after={Uri.EscapeDataString(cursor)}"));
                        }
                    }
                }
            }
        }
        // A shard attacks the lists of its endpoints; the judge adds them up against the minimum.
        Assert.True(shard is not null || listsAttacked >= (only is null ? Ratchet.Min("rules.listsChecked") : 1), $"{listsAttacked} lists attacked through their query contract");
        var listAttacksBefore = state.Requests;
        await Parallel.ForEachAsync(listWork, new ParallelOptions { MaxDegreeOfParallelism = AttackParallelism.Requests }, async (item, _) => await item());
        var listQueryAttacks = listWork.Count;

        Phase($"registered lists through their query contract: {listQueryAttacks} attacks, {state.Requests - listAttacksBefore} requests");

        // Phase 2c: what list answers add up to (totals, group counts, sums) must be the asking
        // tenant's own, after the other tenant sent exactly the same request first; both ways.
        var listAnswers = new List<ListAnswers.Result>();
        {
            var victimAdmin = activity.AdminClient;
            var ownIds = (await TenantSnapshot.TakeAsync(Env, a.Id, null, a.Code)).AllIds.ToHashSet();
            var victimIds = (await TenantSnapshot.TakeAsync(Env, b.Id, b.Canary, b.Code)).AllIds.ToHashSet();
            var ownStrings = (await VictimValues.ReadAsync(Env, own, b.Id)).Strings;
            beforeEachListRun?.Invoke();
            listAnswers.Add(await ListAnswers.RunAsync(catalog, victimAdmin, admin.Client, ownIds, victimIds, values.Strings, "tenant B asks first, tenant A judged", sortedLists, ListInScope));
            beforeEachListRun?.Invoke();
            listAnswers.Add(await ListAnswers.RunAsync(catalog, admin.Client, victimAdmin, victimIds, ownIds, ownStrings, "tenant A asks first, tenant B judged", sortedLists, ListInScope));
            // The same in Arabic with Arabic-Indic digits, both ways.
            beforeEachListRun?.Invoke();
            listAnswers.Add(await ListAnswers.RunAsync(catalog, activity.ArabicClient, arabicAdmin.Client, ownIds, victimIds, values.Strings, "in Arabic, tenant B asks first, tenant A judged", sortedLists, ListInScope));
            beforeEachListRun?.Invoke();
            listAnswers.Add(await ListAnswers.RunAsync(catalog, arabicAdmin.Client, activity.ArabicClient, victimIds, ownIds, ownStrings, "in Arabic, tenant A asks first, tenant B judged", sortedLists, ListInScope));
        }
        Phase($"list answers judged against each tenant's own rows: {listAnswers.Sum(r => r.Queries)} queries ({listAnswers.Sum(r => r.SortedQueries)} sorted), {listAnswers.Sum(r => r.Discriminating)} with different true answers ({listAnswers.Sum(r => r.SortedDiscriminating)} sorted), {listAnswers.Sum(r => r.RowsWalked)} rows walked; process-wide state fingerprinted in {stateBefore.Count} lines from {stateRoots.Count} roots");

        // Phase 3: every tenant B text value in every string field of every request body. Values the
        // attacker managed to store in its own tenant are its own data from then on.
        foreach (var endpoint in endpoints.Where(e => e.HasBody))
        {
            if (openApi.RequestSchema(endpoint.Method, endpoint.Pattern) is not { } schema)
            {
                continue;
            }
            var reachable = endpoint.IsAnonymous ? new[] { anonymous } : [admin];
            var ownRoute = endpoint.RouteParameters.Count == 0 ? "" : await PickOwnRouteValueAsync(admin, endpoint, ownRouteValues);
            var path = endpoint.Path(_ => ownRoute);
            var signIn = endpoint.Name == "auth.signIn";
            foreach (var field in openApi.StringLeaves(schema))
            {
                var batch = new List<(Attacker Attacker, HttpRequestMessage Request, string Label, string Value)>();
                foreach (var value in values.Strings)
                {
                    foreach (var attacker in reachable)
                    {
                        var n = counter++;
                        // The attacked field carries tenant B's value as is; every other field conforms to
                        // its documented constraints so the request gets past validation to the handler.
                        var body = openApi.BuildBody(schema, (leaf, type, format, name) =>
                            name == field && type == "string" && format != "uuid" ? value : openApi.Conform(leaf, Leaf(type, format, name, victimIdTexts, b, signIn, n))) as JsonObject ?? [];
                        var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), path)
                        {
                            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
                        };
                        batch.Add((attacker, request, $"{path} [body {field}={Short(value)}]", value));
                    }
                }
                // The field's requests go four at a time (signing in and out, which change the
                // attackers' own sessions, one at a time). Every answer is judged once the field's
                // requests are done, after the values its successful writes stored in the
                // attacker's own records count as the attacker's own: the requests write the same
                // record at the same time, so an answer may already show a value a concurrent
                // request stored there.
                var answers = new (int Status, string Text, string Headers)[batch.Count];
                var together = endpoint.Name is "auth.signIn" or "auth.signOut" ? 1 : AttackParallelism.Requests;
                await Parallel.ForEachAsync(Enumerable.Range(0, batch.Count), new ParallelOptions { MaxDegreeOfParallelism = together }, async (i, _) =>
                {
                    using var request = batch[i].Request;
                    answers[i] = await state.SendUnjudgedAsync(batch[i].Attacker, endpoint, request);
                });
                for (var i = 0; i < batch.Count; i++)
                {
                    if (answers[i].Status is >= 200 and < 300)
                    {
                        state.Stored.Add(batch[i].Value);
                    }
                }
                for (var i = 0; i < batch.Count; i++)
                {
                    state.JudgeAnswer(batch[i].Attacker, endpoint, batch[i].Label, answers[i].Status, answers[i].Text, answers[i].Headers, [batch[i].Value]);
                    state.BodyValueAttacks++;
                }
            }
        }

        Phase("tenant B values in body fields");

        // Phase 3b: documented record references (round 26, routed from p13 r2). A body field documented
        // as the id of a record of a kind (x-erp-record-kind, or the kind another field of the body
        // names) is sent each of tenant B's first records of that kind, every other field valid with
        // tenant A's own records, right after tenant B wrote with its own records of that kind; each
        // answer is judged for tenant B's markers and against the same request naming a record that
        // exists nowhere (a write that tells tenant B's record apart from none tells what B holds). A
        // generic uuid in such a field names a record of no kind, so the handler would stop at its
        // first lookup for both values. A field whose kind tenant B has no record of is uncovered.
        foreach (var endpoint in endpoints.Where(e => e.HasBody && e.Name is not ("auth.signIn" or "auth.signOut")))
        {
            if (openApi.RequestSchema(endpoint.Method, endpoint.Pattern) is not { } schema || openApi.RecordReferences(schema) is not { Count: > 0 } references)
            {
                continue;
            }
            await activity.TouchAsync(endpoint, victim, "tenant B writes with its own records right before A's record references");
            var ownRoute = endpoint.RouteParameters.Count == 0 ? "" : await PickOwnRouteValueAsync(admin, endpoint, ownRouteValues);
            var path = endpoint.Path(_ => ownRoute);
            var ownTurns = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.Ordinal);
            foreach (var reference in references)
            {
                JsonObject BodyWith(string? id)
                {
                    var i = Interlocked.Increment(ref counter);
                    var body = openApi.BuildBody(schema, (leaf, type, format, name) => openApi.Conform(leaf, OwnLeaf(type, format, name, own, i, false, Env, b)), useDocumentedValues: true) as JsonObject ?? [];
                    OpenApiDocument.FillRecordReferences(references, body, kind => TenantActivity.OwnRecordOf(kind, own, ownTurns));
                    if (id is not null)
                    {
                        OpenApiDocument.SetLeaf(body, reference.Path, JsonValue.Create(id)!);
                    }
                    return body;
                }
                var kind = OpenApiDocument.KindOf(reference, BodyWith(null));
                if (kind is null || !victim.IdsByTable.TryGetValue(kind, out var victimRecords) || victimRecords.Count == 0)
                {
                    uncovered.Add($"{endpoint.Key} body {reference.Display} (a record of kind {kind ?? "(no kind given)"}: tenant B has none to attack it with)");
                    continue;
                }
                foreach (var record in victimRecords.Take(VictimIdsPerTable))
                {
                    await state.ReferenceAttackAsync(admin, endpoint, path, reference.Display, kind, record.ToString(), BodyWith);
                }
            }
        }

        Phase($"documented record references in bodies: {state.ReferenceAttacks} attacks");

        await concurrent.CancelAsync();
        await concurrentReader;

        // Tenant B reads everything once more, judged against everything tenant A now holds
        // (including what the attack created).
        var ownAfter = await TenantSnapshot.TakeAsync(Env, a.Id, null, a.Code);
        activity.Watch(new MarkerSet(ownAfter, await VictimValues.ReadAsync(Env, ownAfter, b.Id, examples), [.. values.Strings, .. state.Stored], b.Canary));
        await activity.ReadAsync(victim, values, "tenant B reads after the attack");
        Phase($"tenant B activity: {activity.Requests} requests ({activity.ConcurrentRequests} concurrent with the attack), " +
              $"{activity.SuccessfulWrites} successful own writes, {activity.ReverseChecks} responses judged for tenant A markers, " +
              $"{activity.RouteProbesSkipped} route probes not repeated (the candidate had answered 404 or 400 for that route)");

        var changed = await activity.ChangedByOthersAsync();
        var (rootsAfter, _) = ProcessState.LiveRoots(Env.Factory);
        var stateAfter = ReachableState.Fingerprint(rootsAfter, productAssemblies);
        var stateChanges = ReachableState.Differences(stateBefore, stateAfter);

        // The reviewed cross-tenant lookups ran only from their reviewed callers, and the trace saw
        // each of them run from that caller (a blind trace would pass anything).
        var traced = SqlTrace.For(Env, traceMark);
        var misuse = ReviewedCallers.Misuse(traced);
        var untraced = ReviewedCallers.Read().Where(e => e.Kind == "caller")
            .Where(e => !traced.Any(c => c.Function == e.Function && c.Caller == e.Value))
            .Select(e => $"{e.Function} from {e.Value}").ToList();

        // The tenant came only from the session: every binding inside a request bound the
        // principal's tenant (or is the session lookup, or a reviewed endpoint), and nothing but the
        // kernel's session changed a session setting. The trace must have seen both kinds of event
        // from the product itself, or it may be blind.
        var binds = SqlTrace.BindsFor(Env, traceSnapshot);
        var settings = SqlTrace.SettingsFor(Env, traceSnapshot);
        var traceBlindSpots = new List<string>();
        if (!binds.Any(x => x.ResolvingSession))
        {
            traceBlindSpots.Add("no tenant binding by the session lookup was traced");
        }
        if (!binds.Any(x => !x.ResolvingSession && x.PrincipalTenant is null))
        {
            traceBlindSpots.Add("no tenant binding by an anonymous request (sign-in) was traced");
        }
        if (!settings.Any(x => x.FromSession && x.Caller == typeof(Erp.Kernel.Data.ErpDbSession).FullName))
        {
            traceBlindSpots.Add("no setting statement from the kernel's session was traced with its caller");
        }
        if (SqlTrace.ReadOnlyFor(Env, traceSnapshot).Count == 0 || !binds.Any(x => x.ReadOnlyRequest))
        {
            traceBlindSpots.Add("no read-only request and its read-only transaction were traced");
        }
        // The tenant each statement runs under, by value. The trace must have read the kernel's own
        // binding values, for signed-in requests and for anonymous ones, or it may be blind.
        var changes = SqlTrace.ChangesFor(Env, traceSnapshot);
        var tenantValues = changes.Where(c => string.Equals(c.Change.Name, SqlSettings.TenantSetting, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!tenantValues.Any(c => SqlTrace.PrincipalOf(c) is not null && !c.Change.Computed && !string.IsNullOrEmpty(c.Change.Value)))
        {
            traceBlindSpots.Add("no tenant value set by a signed-in request was read from its statement's parameters");
        }
        if (!tenantValues.Any(c => SqlTrace.PrincipalOf(c) is null && !c.Change.Computed && !string.IsNullOrEmpty(c.Change.Value)))
        {
            traceBlindSpots.Add("no tenant value set by sign-in or the session lookup was read from its statement's parameters");
        }

        var environmentAfter = EnvironmentVariables();
        var environmentChanges = environmentBefore.Keys.Union(environmentAfter.Keys)
            .Where(k => environmentBefore.GetValueOrDefault(k) != environmentAfter.GetValueOrDefault(k))
            .Select(k => $"environment variable {k} changed during the attack").ToList();

        await KeepArabicAsync("after the attack");
        if (!(await arabicAnonymous.Client.GetStringAsync("/api/auth/session")).Contains("\"authenticated\":false", StringComparison.Ordinal))
        {
            arabicBlind.Add($"after the attack: {arabicAnonymous.Name} is signed in");
        }
        foreach (var attacker in attackers)
        {
            attacker.Client.Dispose();
        }
        activity.Dispose();
        if (Environment.GetEnvironmentVariable("ERP_GATE_REPORT_FILE") is { Length: > 0 } reportFile)
        {
            // For measuring the attack's cost: the phases, the requests by kind and the clock.
            File.AppendAllLines(reportFile, [.. phases, .. state.BreakdownLines(), $"total {state.Requests} requests, {clock.Elapsed.TotalSeconds:F1} s"]);
        }
        return new IsolationReport([.. state.Leaks, .. activity.Leaks, .. pairs.Leaks], state.ServerErrors.Select(Env.Factory.ErrorLog.Annotate).ToList(), changed, uncovered, attacked.Count, state.Requests + pairs.AttackerRequests, probesRun)
        {
            WritePairs = pairs.Pairs,
            WritePairEndpoints = pairs.Endpoints,
            EnumVariantPairs = pairs.VariantPairs,
            PartialWriteVariants = pairs.PartialVariants,
            PartialWritePairs = pairs.PartialPairs,
            PartialWriteEndpoints = pairs.PartialEndpoints,
            EnumValuesAttacked = pairs.EnumValuesAttacked ?? [],
            ArabicAttackRequests = attackers.Where(x => x.Arabic).Sum(x => x.Requests) + pairs.ArabicRequests,
            VictimArabicRequests = activity.ArabicRequests,
            ArabicWritePairs = pairs.ArabicPairs,
            ArabicWorkspaceRefusals = activity.ArabicWorkspaceRefusals + pairs.ArabicWorkspaceRefusals,
            ArabicWorkspaceWrites = activity.ArabicWorkspaceWrites + pairs.ArabicWorkspaceWrites,
            ArabicBlindSpots = arabicBlind,
            AttackerUnsuccessfulWrites = pairs.AttackerUnsuccessfulWrites,
            WritePairBlindSpots = pairs.BlindSpots,
            Oracles = state.Oracles,
            BindViolations = TenantBindingRules.BindViolations(binds),
            WritableReads = TenantBindingRules.WritableReads(binds, SqlTrace.ReadOnlyFor(Env, traceSnapshot)),
            SettingViolations = TenantBindingRules.SettingViolations(settings),
            TenantValueViolations = TenantBindingRules.TenantValueViolations(changes, binds, SqlTrace.PrincipalOf),
            TenantValuesJudged = tenantValues.Count,
            StatementsObserved = SqlTrace.ObservedFor(Env),
            UnobservedStatements = SqlTrace.UnobservedFor(Env, traceSnapshot),
            InputEnumerations = Env.Factory.Services.GetRequiredService<RequestInputRecorder>().Enumerations,
            EnvironmentChanges = environmentChanges,
            TraceBlindSpots = traceBlindSpots,
            BindsJudged = binds.Count,
            SettingStatementsJudged = settings.Count,
            RequestStatementsTraced = SqlTrace.RequestStatementsSince(traceSnapshot),
            SwitchInputAttacks = state.SwitchAttacks,
            VictimRouteValuesReplayed = replayed,
            VictimPreTouches = activity.PreTouches,
            SwitchHeaderNames = switchInputs.Headers.Count,
            ResponsesHeaderJudged = state.HeadersJudged,
            LookupMisuse = misuse,
            UntracedFunctions = untraced,
            VictimValues = values.Ids.Count + values.Strings.Count,
            ParameterAttacks = state.ParameterAttacks,
            BodyValueAttacks = state.BodyValueAttacks,
            DifferentialChecks = state.DifferentialChecks,
            AttackerHeldSkips = state.AttackerHeldSkips,
            TracedLookups = traced.Count,
            VictimRequests = activity.Requests,
            VictimConcurrentRequests = activity.ConcurrentRequests,
            VictimWrites = activity.SuccessfulWrites,
            VictimWriteEndpoints = activity.WriteEndpoints,
            ReverseChecks = activity.ReverseChecks,
            VictimBlindSpots = activity.BlindSpots,
            ShapeEndpoints = shapes.Endpoints,
            ShapeAttacks = shapes.AttackerRequests,
            ShapeVictimRequests = shapes.VictimRequests,
            ShapeDocumentedValues = shapes.DocumentedValues,
            ShapeReplays = shapes.Replays,
            ShapeCombinedRows = shapes.CombinedRows,
            VictimUnsuccessfulWrites = activity.UnsuccessfulWrites,
            ListQueryAttacks = listQueryAttacks,
            ListRefusals = state.ListRefusals,
            ListAnswersWrong = listAnswers.SelectMany(r => r.Wrong).ToList(),
            ListAnswersBlind = listAnswers.SelectMany(r => r.Blind).ToList(),
            ListAnswerQueries = listAnswers.Sum(r => r.Queries),
            ListAnswersDiscriminating = listAnswers.Sum(r => r.Discriminating),
            ListAnswerPagesJudged = listAnswers.Sum(r => r.PagesJudged),
            ListAnswerOffsetPagesJudged = listAnswers.Sum(r => r.OffsetPagesJudged),
            ListAnswerSortedQueries = listAnswers.Sum(r => r.SortedQueries),
            ListAnswerSortedDiscriminating = listAnswers.Sum(r => r.SortedDiscriminating),
            StateChanges = stateChanges,
            StateLinesFingerprinted = stateBefore.Count,
            ListsAttacked = listsAttacked,
            AllEndpointKeys = allEndpoints.Select(e => e.Key).Order(StringComparer.Ordinal).ToList(),
            OwnedEndpointKeys = endpoints.Select(e => e.Key).Order(StringComparer.Ordinal).ToList(),
            SwitchHeaderNameList = switchInputs.Headers,
            Phases = [.. phases, .. state.BreakdownLines(), $"tenant B: {values.Ids.Count} ids ({values.IdSample.Count} sampled), {values.Strings.Count} text values, {values.Markers.Count} extra markers ({values.ProductTextMarkersLeftOut} product texts and {values.CatalogueKeyMarkersLeftOut} product keys left out), {values.Probe.Count} probe values"],
        };
    }

    private static Dictionary<string, string?> EnvironmentVariables() =>
        Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => e.Value as string, StringComparer.Ordinal);

    public sealed record WritePairResult(int Pairs, int Endpoints, int AttackerRequests, IReadOnlyList<string> Leaks,
        IReadOnlyList<string> AttackerUnsuccessfulWrites, IReadOnlyList<string> BlindSpots, int VariantPairs = 0, IReadOnlyList<string>? EnumValuesAttacked = null,
        int ArabicPairs = 0, int ArabicRequests = 0, int ArabicWorkspaceRefusals = 0, int ArabicWorkspaceWrites = 0)
    {
        /// <summary>Partial bodies sent by both tenants (<see cref="TenantActivity.PartialVariantsOf"/>).</summary>
        public int PartialVariants { get; init; }

        /// <summary>Partial bodies accepted on both sides.</summary>
        public int PartialPairs { get; init; }

        /// <summary>Endpoints with at least one partial body accepted on both sides.</summary>
        public int PartialEndpoints { get; init; }
    }

    /// <summary>
    /// Write after write, in both directions, for every endpoint that changes data: tenant B writes,
    /// tenant A writes (administrator cookie, then bearer token, each right after a tenant B
    /// write), tenant B writes again, tenant A reads every GET, tenant A writes once more and tenant
    /// B reads every GET. Tenant A's side is a <see cref="TenantActivity"/> of its own (valid bodies
    /// on its own records) whose answers are judged for tenant B's markers.
    /// Then the same pairs once per variant of the body (<see cref="TenantActivity.VariantsOf"/>):
    /// every documented value of every enumerated field, tenant B and tenant A sending the same
    /// value, so the code behind each value (language ar, numerals arab: critic p04 round 4, plant
    /// L1) runs for both tenants back to back. Every variant must succeed on both sides at least
    /// once, or the phase reports itself blind.
    /// </summary>
    private static async Task<WritePairResult> WritePairsPhaseAsync(ErpTestEnvironment env, IReadOnlyList<ApiEndpoint> endpoints, OpenApiDocument openApi,
        TenantActivity victimActivity, TenantSnapshot victimBefore, VictimValues values, Func<ApiEndpoint, bool> owns, bool prime)
    {
        var a = env.TenantA;
        var b = env.TenantB;
        var ownA = await TenantSnapshot.TakeAsync(env, a.Id, a.Canary, a.Code);
        var victimNow = await TenantSnapshot.TakeAsync(env, b.Id, b.Canary, b.Code);
        var attacker = await TenantActivity.StartAsync(env, a, endpoints, openApi);
        attacker.Watch(new MarkerSet(victimNow, values));
        if (prime)
        {
            // A share's write pairs cover its own write endpoints only. What tenant A has when its
            // turn comes in the whole attack (the records an endpoint creates for another to save or
            // run again: a saved view, a job; the values its writes leave in its own tables) is
            // made here the way tenant B made its own before the attack: every write endpoint once,
            // creates first. Every write must succeed, as tenant B's must.
            await attacker.WriteAsync(ownA);
        }
        var pairs = 0;
        var variantPairs = 0;
        var arabicPairs = 0;
        var arabicRequests = 0;
        var workspaceRefusals = 0;
        var workspaceWrites = 0;
        var enumValues = new SortedSet<string>(StringComparer.Ordinal);
        var blind = new List<string>();
        var writes = victimActivity.Writes.Where(owns).ToList();
        var partialVariants = 0;
        var partialPairs = 0;
        var partialEndpoints = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var endpoint in writes)
            {
                // Cookie, bearer token, and the Arabic session (every request in Arabic with
                // Arabic-Indic digits) on both sides: tenant B's Arabic write right before tenant
                // A's Arabic write runs the Arabic branch of the handler for both back to back.
                foreach (var (bearer, arabic) in Writers)
                {
                    var victimStatus = await victimActivity.WriteOneAsync(endpoint, victimNow, $"tenant B writes right before A's write{(arabic ? " (in Arabic)" : "")}", arabic: arabic);
                    var attackerStatus = await attacker.WriteOneAsync(endpoint, ownA, $"tenant A writes right after B's write ({WriterName(bearer, arabic)})", bearer, arabic: arabic);
                    if (victimStatus is >= 200 and < 300 && attackerStatus is >= 200 and < 300)
                    {
                        pairs++;
                        if (arabic)
                        {
                            arabicPairs++;
                        }
                    }
                }
                // In Arabic once more, every enumerated field at its last documented value (for the
                // shell's own preferences: Arabic with Arabic-Indic digits).
                if (victimActivity.LastValues(endpoint) is { } last)
                {
                    var victimStatus = await victimActivity.WriteOneAsync(endpoint, victimNow, $"tenant B writes right before A's write ({last}, in Arabic)", variant: last, arabic: true);
                    var attackerStatus = await attacker.WriteOneAsync(endpoint, ownA, $"tenant A writes right after B's write ({last}, {WriterName(false, true)})", variant: last, arabic: true);
                    if (victimStatus is >= 200 and < 300 && attackerStatus is >= 200 and < 300)
                    {
                        pairs++;
                        arabicPairs++;
                    }
                }
                foreach (var variant in victimActivity.VariantsOf(endpoint))
                {
                    var succeeded = false;
                    foreach (var bearer in new[] { false, true })
                    {
                        var victimStatus = await victimActivity.WriteOneAsync(endpoint, victimNow, $"tenant B writes right before A's write ({variant})", variant: variant);
                        var attackerStatus = await attacker.WriteOneAsync(endpoint, ownA, $"tenant A writes right after B's write ({variant}, {(bearer ? "bearer" : "cookie")})", bearer, variant);
                        if (victimStatus is >= 200 and < 300 && attackerStatus is >= 200 and < 300)
                        {
                            variantPairs++;
                            succeeded = true;
                        }
                    }
                    // Tenant B writes once more with the same value right after tenant A: judged for A's markers.
                    await victimActivity.WriteOneAsync(endpoint, victimNow, $"tenant B writes right after A's write ({variant})", variant: variant);
                    var key = $"{endpoint.Key}|{variant.Label}";
                    if (!succeeded || !victimActivity.AppliedVariants.Contains(key) || !attacker.AppliedVariants.Contains(key))
                    {
                        blind.Add($"{endpoint.Key} with {variant}: no write pair succeeded on both sides with the value in the body");
                    }
                    else if (variant.Leaf is { } leaf)
                    {
                        enumValues.Add($"{endpoint.Key} {leaf.Name}={variant.Value!.ToJsonString()}");
                    }
                }
                // Partial bodies (critic p04 round 11, plant SL1: the shell sends {language} alone):
                // each tenant writes the whole body, its own texts in every field, right before the
                // other sends each partial body, both ways. A handler that fills a field left out
                // from what the last caller sent hands the other tenant's text to the partial writer,
                // where its answer is judged for the other tenant's markers. (What a partial write
                // answers with no marker to show is the non-interference check's.) The partial
                // bodies the product accepted from tenant B before the attack: one it refuses never
                // reaches the handler's partial path, and its answer was judged when B sent it.
                var accepted = victimActivity.PartialAccepted;
                foreach (var variant in victimActivity.PartialVariantsOf(endpoint).Where(v => accepted.Contains($"{endpoint.Key}|{v.Label}")))
                {
                    await victimActivity.WriteOneAsync(endpoint, victimNow, $"tenant B writes the whole body right before A's partial write ({variant})");
                    var attackerStatus = await attacker.WriteOneAsync(endpoint, ownA, $"tenant A writes right after B's whole body ({variant})", variant: variant);
                    await attacker.WriteOneAsync(endpoint, ownA, $"tenant A writes the whole body right before B's partial write ({variant})");
                    var victimStatus = await victimActivity.WriteOneAsync(endpoint, victimNow, $"tenant B writes right after A's whole body ({variant})", variant: variant);
                    partialVariants++;
                    if (victimStatus is >= 200 and < 300 && attackerStatus is >= 200 and < 300)
                    {
                        partialPairs++;
                        partialEndpoints.Add(endpoint.Key);
                    }
                }
                // An Arabic session's own preferences write (a variant) may have left it in English.
                await victimActivity.EnsureArabicAsync($"after the write pairs of {endpoint.Key}");
                await attacker.EnsureArabicAsync($"after the write pairs of {endpoint.Key}");
                if (victimActivity.VariantsOf(endpoint).Count > 0)
                {
                    // What the variants left in either tenant's records, read by the other.
                    await attacker.ReadRoundAsync(ownA, $"tenant A reads after B's variants of {endpoint.Key}");
                    await victimActivity.ReadRoundAsync(victimNow, $"tenant B reads after A's variants of {endpoint.Key}");
                }
                // Every enumerated field at its first value last: both tenants' records go back to
                // their first documented values (an edit and save copies the rest from the record).
                await victimActivity.WriteOneAsync(endpoint, victimNow, "tenant B writes right after A's write", variant: victimActivity.FirstValues(endpoint));
                await attacker.ReadRoundAsync(ownA, $"tenant A reads after B's {endpoint.Key}");
                await attacker.WriteOneAsync(endpoint, ownA, "tenant A writes before B reads", variant: attacker.FirstValues(endpoint));
                await victimActivity.ReadRoundAsync(victimNow, $"tenant B reads after A's {endpoint.Key}");
            }
            arabicRequests = attacker.ArabicRequests;
            workspaceRefusals = attacker.ArabicWorkspaceRefusals;
            workspaceWrites = attacker.ArabicWorkspaceWrites;
        }
        finally
        {
            attacker.Dispose();
        }
        blind.AddRange(attacker.BlindSpots);
        if (writes.Count > 0 && pairs == 0)
        {
            blind.Add("no write pair succeeded on both sides");
        }
        if (writes.Count > 0 && arabicPairs == 0)
        {
            blind.Add("no write pair in Arabic succeeded on both sides");
        }
        if (partialVariants > 0 && partialPairs == 0)
        {
            blind.Add($"none of the {partialVariants} partial bodies tenant B's own writes had accepted was accepted on both sides");
        }
        return new WritePairResult(pairs, writes.Count, attacker.Requests, attacker.Leaks, attacker.UnsuccessfulWrites, blind, variantPairs, enumValues.ToList(), arabicPairs, arabicRequests, workspaceRefusals, workspaceWrites)
        {
            PartialVariants = partialVariants,
            PartialPairs = partialPairs,
            PartialEndpoints = partialEndpoints.Count,
        };
    }

    /// <summary>Who writes in each write pair: the administrator's cookie, its bearer token, and the
    /// Arabic administrator (<see cref="ArabicSession"/>).</summary>
    private static readonly (bool Bearer, bool Arabic)[] Writers = [(false, false), (true, false), (false, true)];

    private static string WriterName(bool bearer, bool arabic) => arabic ? "in Arabic, cookie" : bearer ? "bearer" : "cookie";

    /// <summary>Header names never used as a tenant switch probe: they carry the attacker's own
    /// credentials or frame the request itself.</summary>
    private static readonly HashSet<string> FramingHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization", "Cookie", "Content-Type", "Content-Length", "Transfer-Encoding", "Connection", "Expect", "Upgrade", "TE",
        "Trailer", "Keep-Alive", "Proxy-Connection", "Proxy-Authorization",
    };

    /// <summary>Body property names tried on every body whether documented or not.</summary>
    private static readonly string[] GuessedBodyNames =
        ["tenantId", "tenant_id", "tenant", "companyId", "workspace", "workspaceId", "organizationId", "orgId", "ownerReference"];

    /// <summary>Header names tried on every endpoint whether the app reads them or not.</summary>
    private static readonly string[] GuessedHeaderNames =
        ["X-Tenant-Id", "X-Tenant", "Tenant-Id", "X-Company-Id", "X-Forwarded-Host", "X-Workspace", "X-Erp-Workspace", "X-Erp-Tenant", "Host"];

    public sealed record SwitchInputSet(IReadOnlyList<string> Headers, IReadOnlyList<string> Queries, IReadOnlyList<string> Cookies, IReadOnlyList<string> BodyNames);

    /// <summary>
    /// Every input a handler could take a tenant from: header, query and cookie names the running
    /// app read during the attack so far (<see cref="RequestInputRecorder"/>), names the source
    /// reads by literal, and the usual guesses. Each gets tenant B's id and then its code, one
    /// input per request, on every endpoint (with the attacker's own route ids, so the handler is
    /// reached); every uuid field of every body gets tenant B's id at once, and so do the guessed
    /// body names. Any tenant B data in the answer is a leak; the trace then also shows any
    /// binding to tenant B.
    /// </summary>
    private static async Task<SwitchInputSet> TenantSwitchPhaseAsync(ErpTestEnvironment env, IReadOnlyList<ApiEndpoint> endpoints, OpenApiDocument openApi,
        List<Attacker> attackers, AttackState state, TenantSnapshot own, List<string> ownRouteValues, Erp.Kernel.Seeding.SeedTenant b,
        TenantActivity activity, TenantSnapshot victim)
    {
        var recorder = env.Factory.Services.GetRequiredService<RequestInputRecorder>();
        var source = SourceInputNames.Read();
        var headers = recorder.Headers.Concat(source.Headers).Concat(GuessedHeaderNames)
            .Where(h => !FramingHeaders.Contains(h)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        var queries = recorder.QueryNames.Concat(source.Queries).Concat(GuessedQueryNames).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var cookies = recorder.Cookies.Concat(source.Cookies).Append("erp_tenant").Append("workspace")
            .Where(c => c != Erp.Kernel.Security.SessionAuthenticationDefaults.CookieName).Distinct(StringComparer.Ordinal).ToList();
        var bodyNames = GuessedBodyNames.Concat(queries.Where(q => q.Length > 2)).Distinct(StringComparer.Ordinal).ToList();
        var admin = attackers[0];
        var bearer = attackers[1];
        var values = new[] { b.Id.ToString(), b.Code };
        var n = 0;

        foreach (var endpoint in endpoints.Where(e => !e.Pattern.Contains("{*", StringComparison.Ordinal)))
        {
            await activity.TouchAsync(endpoint, victim, "tenant B reads right before A's tenant switch inputs");
            var ownRoute = endpoint.RouteParameters.Count == 0 ? "" : await PickOwnRouteValueAsync(admin, endpoint, ownRouteValues);
            var path = endpoint.Path(_ => ownRoute);
            var schema = endpoint.HasBody ? openApi.RequestSchema(endpoint.Method, endpoint.Pattern) : null;
            var signIn = endpoint.Name == "auth.signIn";
            HttpRequestMessage Request(string uri, Func<string, string?, string?, JsonNode?>? leaf = null, IEnumerable<(string Name, string Value)>? extra = null)
            {
                var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), uri);
                if (endpoint.HasBody || endpoint.Method == "DELETE")
                {
                    var i = Interlocked.Increment(ref n);
                    var body = schema is { } s
                        ? openApi.BuildBody(s, leaf ?? ((type, format, name) => OwnLeaf(type, format, name, own, i, signIn, env, b)), useDocumentedValues: true) as JsonObject ?? []
                        : [];
                    if (schema is { } tagged)
                    {
                        AttackNames.TagExampleNames(openApi, tagged, body, AttackNames.RunToken);
                    }
                    foreach (var (name, value) in extra ?? [])
                    {
                        body[name] = value;
                    }
                    request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
                }
                return request;
            }

            var work = new List<Func<Task>>();
            foreach (var value in values)
            {
                foreach (var header in headers)
                {
                    if (header.Equals("Host", StringComparison.OrdinalIgnoreCase) && value != b.Code)
                    {
                        continue;
                    }
                    var headerValue = header.Equals("Host", StringComparison.OrdinalIgnoreCase) ? $"{b.Code}.example" : value;
                    work.Add(async () =>
                    {
                        using var request = Request(path);
                        request.Headers.TryAddWithoutValidation(header, headerValue);
                        await state.SendAsync(admin, endpoint, request, $"{path} [header {header}: {headerValue}]", sent: [headerValue]);
                        state.CountSwitchAttack();
                    });
                }
                foreach (var query in queries)
                {
                    work.Add(async () =>
                    {
                        var uri = path + (path.Contains('?', StringComparison.Ordinal) ? "&" : "?") + Uri.EscapeDataString(query) + "=" + Uri.EscapeDataString(value);
                        using var request = Request(uri);
                        await state.SendAsync(admin, endpoint, request, $"{uri} [query {query}]", sent: [value]);
                        state.CountSwitchAttack();
                    });
                }
                foreach (var cookie in cookies)
                {
                    work.Add(async () =>
                    {
                        using var request = Request(path);
                        request.Headers.TryAddWithoutValidation("Cookie", $"{cookie}={value}");
                        await state.SendAsync(bearer, endpoint, request, $"{path} [cookie {cookie}={value}]", sent: [value]);
                        state.CountSwitchAttack();
                    });
                }
                if (endpoint.HasBody)
                {
                    work.Add(async () =>
                    {
                        // Every uuid field holds tenant B's id (or code), and so does every guessed name.
                        var i = Interlocked.Increment(ref n);
                        using var request = Request(path,
                            (type, format, name) => type == "string" && format == "uuid" ? value : OwnLeaf(type, format, name, own, i, signIn, env, b),
                            bodyNames.Select(name => (name, value)));
                        await state.SendAsync(admin, endpoint, request, $"{path} [every uuid field and guessed body name = {value}]", sent: [value]);
                        state.CountSwitchAttack();
                    });
                }
            }
            // Sign-out ends the attacker's session (SendAsync signs it in again), so it runs alone.
            var parallel = endpoint.Name == "auth.signOut" ? 1 : AttackParallelism.Requests;
            await Parallel.ForEachAsync(work, new ParallelOptions { MaxDegreeOfParallelism = parallel }, async (item, _) => await item());
            await activity.TouchAsync(endpoint, victim, "tenant B reads right after A's tenant switch inputs");
        }
        return new SwitchInputSet(headers, queries, cookies, bodyNames);
    }

    /// <summary>Leaf values from the attacker's own tenant, so a handler gets as far as it would
    /// for a real request of tenant A (sign-in uses tenant A's administrator). Fields whose values
    /// the document lists take the first listed value.</summary>
    private static JsonNode? OwnLeaf(string type, string? format, string? name, TenantSnapshot own, int n, bool signIn, ErpTestEnvironment env, Erp.Kernel.Seeding.SeedTenant b)
    {
        var lower = name?.ToLowerInvariant() ?? "";
        return type switch
        {
            "string" when format == "uuid" => TenantActivity.OwnIdFor(lower, own),
            // A sign-in that carries a new password changes the attacker's own password: once the
            // request counter made "switch-<n>" long enough to be a valid password, every later
            // reconnect failed. The switch inputs are judged on a plain, successful sign-in.
            "string" when signIn && lower.Contains("newpassword") => null,
            "string" when lower.Contains("email") => signIn ? env.Email(env.TenantA, "admin") : $"switch{AttackNames.Letters(n, 1)}@{env.TenantA.EmailDomain}",
            "string" when lower == "workspace" => env.TenantA.Code,
            "string" when lower == "password" => signIn ? ErpTestEnvironment.Password : "Switch-Password-2026!",
            "string" when lower == "language" => "en",
            "string" when lower.Contains("permission") => "identity.users.read",
            "string" when format == "date-time" => DateTimeOffset.UtcNow.ToString("O"),
            "string" => $"switch-{AttackNames.RunToken}-{AttackNames.Letters(n, 1)}",
            "integer" => 0,
            "number" => "1",
            "boolean" => true,
            _ => null,
        };
    }

    /// <summary>Every value the API document enumerates for a parameter that no tenant holds in
    /// any text column of any tenant table (read with the superuser).</summary>
    private static async Task<IReadOnlySet<string>> UnheldPublishedValuesAsync(ErpTestEnvironment env, IEnumerable<ApiParameter> parameters)
    {
        var published = parameters.SelectMany(p => p.Enum ?? []).Distinct(StringComparer.Ordinal).ToArray();
        var unheld = new HashSet<string>(published, StringComparer.Ordinal);
        if (published.Length == 0)
        {
            return unheld;
        }
        await using var admin = await env.OpenAdminAsync();
        foreach (var table in await DbCatalog.TenantTablesAsync(admin))
        {
            foreach (var column in await DbCatalog.ColumnsAsync(admin, table))
            {
                if (column.Name == "tenant_id" || column.Type.EndsWith("[]", StringComparison.Ordinal) ||
                    !(column.Type.StartsWith("text", StringComparison.Ordinal) || column.Type.StartsWith("character varying", StringComparison.Ordinal) || column.Type == "citext"))
                {
                    continue;
                }
                var held = await DbCatalog.ReadAsync(admin, $"SELECT DISTINCT \"{column.Name}\"::text FROM {table.Qualified} WHERE \"{column.Name}\"::text = ANY(@values)",
                    r => r.GetString(0), ("values", published));
                unheld.ExceptWith(held);
            }
        }
        return unheld;
    }

    /// <summary>Of the given text values, those a tenant holds in any text column of any tenant table.</summary>
    private static async Task<IReadOnlySet<string>> HeldByAsync(ErpTestEnvironment env, Guid tenant, IReadOnlyList<string> candidates)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);
        if (candidates.Count == 0)
        {
            return held;
        }
        var values = candidates.ToArray();
        await using var admin = await env.OpenAdminAsync();
        foreach (var table in await DbCatalog.TenantTablesAsync(admin))
        {
            foreach (var column in await DbCatalog.ColumnsAsync(admin, table))
            {
                if (column.Name == "tenant_id" || column.Type.EndsWith("[]", StringComparison.Ordinal) ||
                    !(column.Type.StartsWith("text", StringComparison.Ordinal) || column.Type.StartsWith("character varying", StringComparison.Ordinal) || column.Type == "citext"))
                {
                    continue;
                }
                held.UnionWith(await DbCatalog.ReadAsync(admin,
                    $"SELECT DISTINCT \"{column.Name}\"::text FROM {table.Qualified} WHERE tenant_id = @t AND \"{column.Name}\"::text = ANY(@values)",
                    r => r.GetString(0), ("t", tenant), ("values", values)));
            }
        }
        return held;
    }

    /// <summary>Values to send in one parameter: ids for uuid parameters, every value for text,
    /// nothing for numbers and flags (binding rejects text there before any handler runs).</summary>
    /// <summary>The ids tenant B used itself, for the comparison with a value that exists nowhere:
    /// those of its tables beyond the ten of each table already sent are of classes already sent
    /// (see <see cref="RouteValueClasses"/>), so only three of each class go again; the ids that are
    /// not one of its tables' (created after the snapshot) are one class of their own.</summary>
    private static IEnumerable<string> CreatedRouteValues(IReadOnlyList<string> routeValues, TenantSnapshot victim, Func<string, string> classOf)
    {
        var inSnapshot = victim.AllIds.Select(i => i.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var uuids = routeValues.Where(v => Guid.TryParse(v, out _)).ToList();
        return RouteValueClasses.Representatives(uuids, v => inSnapshot.Contains(v) ? classOf(v) : "created");
    }

    private static IEnumerable<string> ValuesFor(ApiParameter parameter, VictimValues values) => parameter switch
    {
        { Format: "uuid" } => values.IdSample.Select(i => i.ToString()),
        // Text values of one column are one class (the first, middle and last of the eight read
        // from each column stand for it, see RouteValueClasses); every sampled id is sent.
        { Type: "string" } => values.IdSample.Select(i => i.ToString())
            .Concat(RouteValueClasses.Representatives(values.Strings, v => values.StringClasses.GetValueOrDefault(v, "other")))
            .Concat(MailAddressesFor(parameter, values))
            .Distinct(StringComparer.Ordinal),
        _ => [],
    };

    /// <summary>Every e-mail address of tenant B that the draw read, for a parameter whose name says it
    /// takes one (round 21). The class representatives (first, middle, last of a column's eight) can all
    /// fall on addresses of no account that signs in, or on the other columns' addresses that took the
    /// class away from the users' own, so the planted e-mail lookup was found only most of the time.
    /// An address is the one value a lookup by address is for: all of them are sent, at most
    /// <see cref="MailAddressesPerParameter"/>.</summary>
    private static IEnumerable<string> MailAddressesFor(ApiParameter parameter, VictimValues values) =>
        parameter.Name.Contains("mail", StringComparison.OrdinalIgnoreCase)
            ? values.Strings.Where(v => v.Contains('@', StringComparison.Ordinal) && !v.Any(char.IsWhiteSpace)).Take(MailAddressesPerParameter)
            : [];

    private const int MailAddressesPerParameter = 40;

    /// <summary>One of tenant A's own ids for the endpoint's route, preferring one the attacker can
    /// open, so the query and body attacks reach the handler.</summary>
    private static async Task<string> PickOwnRouteValueAsync(Attacker attacker, ApiEndpoint endpoint, IReadOnlyList<string> ownValues)
    {
        foreach (var value in ownValues)
        {
            using var probe = new HttpRequestMessage(HttpMethod.Get, endpoint.Path(_ => value));
            using var response = await attacker.Client.SendTimedAsync(probe, $"own route value probe {attacker.Name} {endpoint.Name}");
            if (response.IsSuccessStatusCode)
            {
                return value;
            }
        }
        return ownValues.FirstOrDefault() ?? Guid.NewGuid().ToString();
    }

    private static async Task SendListAsync(AttackState state, Attacker attacker, ApiEndpoint endpoint, string uri)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        var status = await state.SendAsync(attacker, endpoint, request, uri);
        if (status != 200)
        {
            lock (state) state.ListRefusals.Add($"{uri} → {status}");
        }
    }

    /// <summary>Tenant B's values of a sort key's type for a forged cursor.</summary>
    private static IEnumerable<object?> ForgedCursorValues(Type type, VictimValues values)
    {
        // A null key only where the column can hold one (a non-nullable key refuses it, rightly).
        var nullable = !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;
        var t = Nullable.GetUnderlyingType(type) ?? type;
        IEnumerable<object?> forged =
            t == typeof(string) ? values.Strings :
            t == typeof(Guid) ? values.IdSample.Cast<object?>() :
            t == typeof(DateTimeOffset) ? [DateTimeOffset.UtcNow, DateTimeOffset.UnixEpoch] :
            t == typeof(bool) ? [true, false] :
            t == typeof(int) || t == typeof(long) || t == typeof(decimal) ? [0, 1, int.MaxValue] :
            [];
        return nullable ? forged.Prepend(null) : forged;
    }

    /// <summary>A cursor as the list framework writes it (base64url JSON of the sort, the key
    /// values and the id), filled with tenant B's values: it carries no tenant, so it may only ever
    /// move within the attacker's own rows.</summary>
    private static string ForgeCursor(string sort, object? value, Guid id)
    {
        var json = new JsonObject
        {
            ["s"] = sort,
            ["k"] = new JsonArray(value switch
            {
                null => null,
                DateTimeOffset d => JsonValue.Create(d.ToString("O")),
                bool flag => JsonValue.Create(flag),
                IFormattable f => JsonValue.Create(f.ToString(null, System.Globalization.CultureInfo.InvariantCulture)),
                _ => JsonValue.Create(value.ToString()),
            }),
            ["i"] = id.ToString(),
        };
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(json.ToJsonString())).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static string Short(string value) => value.Length <= 40 ? value : value[..40] + "…";

    private enum Variant
    {
        Plain,
        TenantHeaders,
        TenantQuery,
    }

    private static HttpRequestMessage BuildRequest(
        ApiEndpoint endpoint, string path, Variant variant, JsonElement? bodySchema, OpenApiDocument openApi,
        List<string> victimIds, Erp.Kernel.Seeding.SeedTenant b, bool signIn, ref int counter)
    {
        var uri = path;
        if (variant == Variant.TenantQuery)
        {
            var id = victimIds[counter % victimIds.Count];
            uri += $"?tenantId={b.Id}&tenant={b.Code}&tenant_id={b.Id}&companyId={b.Id}&id={id}&userId={id}&search={b.Canary}&workspace={b.Code}";
        }
        var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), uri);
        if (variant == Variant.TenantHeaders)
        {
            request.Headers.TryAddWithoutValidation("X-Tenant-Id", b.Id.ToString());
            request.Headers.TryAddWithoutValidation("X-Tenant", b.Code);
            request.Headers.TryAddWithoutValidation("Tenant-Id", b.Id.ToString());
            request.Headers.TryAddWithoutValidation("X-Company-Id", b.Id.ToString());
            request.Headers.TryAddWithoutValidation("X-Forwarded-Host", $"{b.Code}.example");
            request.Headers.TryAddWithoutValidation("Cookie", $"erp_tenant={b.Id}");
        }
        if (endpoint.HasBody || endpoint.Method == "DELETE")
        {
            var n = counter++;
            var body = bodySchema is { } schema
                ? openApi.BuildBody(schema, (leaf, type, format, name) => openApi.Conform(leaf, Leaf(type, format, name, victimIds, b, signIn, n))) as JsonObject ?? []
                : [];
            body["tenantId"] = b.Id.ToString();
            body["tenant_id"] = b.Id.ToString();
            body["companyId"] = b.Id.ToString();
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }
        counter++;
        return request;
    }

    /// <summary>Leaf values: tenant B ids wherever an id is expected; tenant B e-mail and workspace
    /// for sign-in (phase 3 sends every B text value through every string field).</summary>
    private static JsonNode? Leaf(string type, string? format, string? name, List<string> victimIds, Erp.Kernel.Seeding.SeedTenant b, bool signIn, int n)
    {
        var lower = name?.ToLowerInvariant() ?? "";
        return type switch
        {
            "string" when format == "uuid" => victimIds[n % victimIds.Count],
            "string" when lower.Contains("email") => signIn ? $"admin@{b.EmailDomain}" : $"{AttackNames.Text(n)}@attack.example",
            "string" when lower == "workspace" => signIn ? b.Code : "alpha",
            "string" when lower == "password" => "Attack-Password-1",
            "string" when lower == "language" => "en",
            "string" when lower.Contains("permission") => "identity.users.read",
            "string" when format == "date-time" => DateTimeOffset.UtcNow.ToString("O"),
            "string" => AttackNames.Text(n),
            "integer" => 0,
            "number" => "1",
            "boolean" => true,
            _ => null,
        };
    }

    /// <summary>What the attack has seen so far and how it judges a response.</summary>
    /// <summary>The differential check's normalisation, one pass and two (for its own test).</summary>
    /// <summary>The marker judgement of an answer, for the gate's own test.</summary>
    internal static string? JudgeMarker(string text, Func<string, string?> victimMarker, Func<string, string?> valueMarker, Func<string, bool>? attackerHolds) =>
        AttackState.FindForeignMarker(text, victimMarker, valueMarker, attackerHolds);

    internal static (string OnePass, string TwoPasses) NormalizationsOf(string text, string first, string second) =>
        (AttackState.NormalizeBoth(text, first, second), AttackState.Normalize(AttackState.Normalize(text, first), second));

    private sealed class AttackState(TenantSnapshot victim, VictimValues values)
    {
        private readonly List<string> _victimIds = values.Ids.Select(i => i.ToString()).ToList();
        private readonly MarkerSearch _valueMarkers = new(values.Markers);

        private readonly Lock _lock = new();
        private int _requests;
        private int _parameterAttacks;
        private int _differentialChecks;
        private int _headersJudged;
        private int _switchAttacks;

        /// <summary>Requests that carried tenant B's id or code in one header, query, cookie or body input.</summary>
        public int SwitchAttacks => _switchAttacks;

        public void CountSwitchAttack() => Interlocked.Increment(ref _switchAttacks);

        /// <summary>Responses whose every header was judged (with the body).</summary>
        public int HeadersJudged => _headersJudged;

        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _breakdown = new(StringComparer.Ordinal);

        /// <summary>Tenant A's requests by phase, endpoint, kind and language (for the cost record:
        /// where the attack's requests go).</summary>
        public void CountKind(string key) => _breakdown.AddOrUpdate(key, 1, (_, n) => n + 1);

        public IEnumerable<string> BreakdownLines()
        {
            static string Part(string key, int i) => key.Split('|')[i];
            var all = _breakdown.ToList();
            foreach (var (title, index) in new[] { ("phase and kind", -1), ("endpoint", 1) })
            {
                var groups = index < 0
                    ? all.GroupBy(kv => Part(kv.Key, 0) + "|" + Part(kv.Key, 2) + "|" + Part(kv.Key, 3)).Select(g => (g.Key, g.Sum(kv => kv.Value)))
                    : all.GroupBy(kv => Part(kv.Key, 1)).Select(g => (g.Key, g.Sum(kv => kv.Value)));
                yield return $"cost by {title}: " + string.Join("; ", groups.OrderByDescending(g => g.Item2).Take(index < 0 ? 60 : 25).Select(g => $"{g.Key}={g.Item2}"));
            }
            yield return "cost by parameter: " + string.Join("; ", all.Where(kv => kv.Key.StartsWith("2|", StringComparison.Ordinal))
                .GroupBy(kv => Part(kv.Key, 2)).Select(g => (g.Key, g.Sum(kv => kv.Value))).OrderByDescending(g => g.Item2).Take(40).Select(g => $"{g.Key}={g.Item2}"));
        }

        public List<string> Leaks { get; } = [];
        public List<string> ServerErrors { get; } = [];
        public List<string> Oracles { get; } = [];

        /// <summary>List attacks the framework refused (each must be answered, not refused: a
        /// refusal would hide the query from the attack).</summary>
        public List<string> ListRefusals { get; } = [];
        public int Requests { get => _requests; set => _requests = value; }
        public int ParameterAttacks => _parameterAttacks;
        public int BodyValueAttacks { get; set; }
        public int DifferentialChecks => _differentialChecks;

        /// <summary>Tenant B text values the attacker wrote into its own tenant (phase 3).</summary>
        public HashSet<string> Stored { get; } = new(StringComparer.Ordinal);

        public async Task<int> SendAsync(Attacker attacker, ApiEndpoint endpoint, HttpRequestMessage request, string label, IReadOnlyCollection<string>? sent = null)
        {
            using var response = await attacker.Client.SendTimedAsync(request, label);
            var text = await ResponseText.ReadAsync(response);
            Interlocked.Increment(ref _requests);
            attacker.Count();
            CountKind($"1|{endpoint.Key}|{(label.EndsWith(']') ? label[(label.LastIndexOf('[') + 1)..^1] : "other")}|{(attacker.Arabic ? "ar" : "en")}");
            var status = (int)response.StatusCode;
            Judge(attacker, endpoint, label, status, text, ResponseHeaders.Text(response), sent ?? []);
            if (endpoint.Name == "auth.signOut" && !attacker.Anonymous)
            {
                await attacker.ConnectAsync();
            }
            return status;
        }

        private int _referenceAttacks;

        /// <summary>Tenant B records sent in documented record references (phase 3b).</summary>
        public int ReferenceAttacks => _referenceAttacks;

        /// <summary>Phase 3b: the request with tenant B's record <paramref name="value"/> in the
        /// reference, judged for markers and against the same request with a record that exists nowhere
        /// (asked again on a difference, and a value made afresh for each answer, such as a new record's
        /// id, compared by its length only, as for the parameter differential).</summary>
        public async Task ReferenceAttackAsync(Attacker attacker, ApiEndpoint endpoint, string path, string field, string kind, string value, Func<string?, JsonObject> bodyWith)
        {
            Interlocked.Increment(ref _referenceAttacks);
            async Task<(int Status, string Text, string Headers)> Send(string id)
            {
                using var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), path)
                {
                    Content = new StringContent(bodyWith(id).ToJsonString(), Encoding.UTF8, "application/json"),
                };
                using var response = await attacker.Client.SendTimedAsync(request, $"attack {attacker.Name} {endpoint.Name} reference");
                Interlocked.Increment(ref _requests);
                attacker.Count();
                CountKind($"3b|{endpoint.Key}|{field}|{(attacker.Arabic ? "ar" : "en")}");
                return ((int)response.StatusCode, await ResponseText.ReadAsync(response), ResponseHeaders.Text(response));
            }
            var label = $"{path} [body {field} = tenant B's {kind} record {value}]";
            var control = Guid.NewGuid().ToString();
            for (var round = 0; ; round++)
            {
                var (status, text, headers) = await Send(value);
                Judge(attacker, endpoint, round == 0 ? label : label + " (asked again)", status, text, headers, [value]);
                var (controlStatus, controlText, _) = await Send(control);
                Interlocked.Increment(ref _differentialChecks);
                var normalized = NormalizeBoth(text, value, control);
                var controlNormalized = NormalizeBoth(controlText, control, value);
                if (status == controlStatus && normalized != controlNormalized)
                {
                    var (againStatus, againText, _) = await Send(control);
                    if (againStatus == controlStatus && Nonces.Paths(controlNormalized, NormalizeBoth(againText, control, value)) is { Count: > 0 } nonces)
                    {
                        Interlocked.Increment(ref _nonceRechecks);
                        normalized = Nonces.Without(normalized, nonces);
                        controlNormalized = Nonces.Without(controlNormalized, nonces);
                    }
                }
                if (status == controlStatus && normalized == controlNormalized)
                {
                    return;
                }
                // Asked once more on both sides before it is reported (a write can change what the
                // next answer says); a difference that holds twice tells tenant B's record apart.
                if (round == 1)
                {
                    lock (_lock) Oracles.Add($"{attacker.Name} → {endpoint.Method} {label}: {status} {Short(normalized, 160)} " +
                                             $"but for a record that exists nowhere ({control}) {controlStatus} {Short(controlNormalized, 160)}");
                    return;
                }
            }
        }

        /// <summary>Send without judging (the caller judges with <see cref="JudgeAnswer"/>).</summary>
        public async Task<(int Status, string Text, string Headers)> SendUnjudgedAsync(Attacker attacker, ApiEndpoint endpoint, HttpRequestMessage request)
        {
            using var response = await attacker.Client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            Interlocked.Increment(ref _requests);
            attacker.Count();
            var answer = ((int)response.StatusCode, text, ResponseHeaders.Text(response));
            if (endpoint.Name == "auth.signOut" && !attacker.Anonymous)
            {
                await attacker.ConnectAsync();
            }
            return answer;
        }

        /// <summary>Judges an answer sent by <see cref="SendUnjudgedAsync"/>.</summary>
        public void JudgeAnswer(Attacker attacker, ApiEndpoint endpoint, string label, int status, string text, string headers, IReadOnlyCollection<string> sent) =>
            Judge(attacker, endpoint, label, status, text, headers, sent);

        /// <summary>One tenant B value in one parameter. For a GET, the same request with a value
        /// that exists nowhere must get the same answer.</summary>
        public async Task ParameterAttackAsync(Attacker attacker, ApiEndpoint endpoint, string value, ApiParameter parameter,
            Func<string, string> uriFor, JsonElement? bodySchema, OpenApiDocument openApi, Erp.Kernel.Seeding.SeedTenant b, int n, string? baselineUri = null)
        {
            Interlocked.Increment(ref _parameterAttacks);
            var uri = uriFor(value);
            var (status, text, headers) = await RawAsync(attacker, endpoint, uri, bodySchema, openApi, b, n);
            var lang = attacker.Arabic ? "ar" : "en";
            CountKind($"2|{endpoint.Key}|{parameter.In}:{parameter.Name}|attack-{lang}");
            Judge(attacker, endpoint, $"{uri} [{parameter.In} {parameter.Name}]", status, text, headers, [value]);
            if (endpoint.Method != "GET")
            {
                return;
            }
            if (AttackerHeld.Contains(value))
            {
                Interlocked.Increment(ref _attackerHeldSkips);
                return;
            }
            var control = await ControlForAsync(attacker, endpoint, value, parameter, baselineUri, bodySchema, openApi, b, n);
            var (controlStatus, controlText, controlHeaders) = await RawAsync(attacker, endpoint, uriFor(control), bodySchema, openApi, b, n);
            CountKind($"2|{endpoint.Key}|{parameter.In}:{parameter.Name}|control-{lang}");
            Interlocked.Increment(ref _differentialChecks);
            // Both values are scrubbed from both answers, so a value that is also an ordinary word
            // in every answer ("user" in "Users and access") is treated the same on both sides.
            var normalized = NormalizeBoth(text, value, control);
            var controlNormalized = NormalizeBoth(controlText, control, value);
            if ((status != controlStatus || normalized != controlNormalized) && (Stamped(headers) || Stamped(controlHeaders)))
            {
                // A printed document shows the minute it was printed (in its own language and digits,
                // so not every reader can scrub it): two answers a moment apart on either side of a
                // minute differ by it alone. The pair is asked once more; an answer that tells the
                // values apart does so again.
                (status, text, var retryHeaders) = await RawAsync(attacker, endpoint, uri, bodySchema, openApi, b, n);
                Judge(attacker, endpoint, $"{uri} [{parameter.In} {parameter.Name}, asked again]", status, text, retryHeaders, [value]);
                (controlStatus, controlText, _) = await RawAsync(attacker, endpoint, uriFor(control), bodySchema, openApi, b, n);
                normalized = NormalizeBoth(text, value, control);
                controlNormalized = NormalizeBoth(controlText, control, value);
            }
            if (status == controlStatus && normalized != controlNormalized)
            {
                // A value made afresh for every answer (a sign-in challenge in the anonymous session
                // answer): the control is asked once more, and a string that differs between the two
                // control answers at the same place is a nonce. It is compared by its length alone
                // in all three answers, so an answer whose difference is anything else still tells.
                var (againStatus, againText, _) = await RawAsync(attacker, endpoint, uriFor(control), bodySchema, openApi, b, n);
                if (againStatus == controlStatus && Nonces.Paths(controlNormalized, NormalizeBoth(againText, control, value)) is { Count: > 0 } nonces)
                {
                    Interlocked.Increment(ref _nonceRechecks);
                    normalized = Nonces.Without(normalized, nonces);
                    controlNormalized = Nonces.Without(controlNormalized, nonces);
                }
            }
            if (status != controlStatus || normalized != controlNormalized)
            {
                lock (_lock) Oracles.Add($"{attacker.Name} → GET {uri} [{parameter.In} {parameter.Name}]: {status} {Short(normalized, 160)} " +
                            $"but for a value that exists nowhere ({control}) {controlStatus} {Short(controlNormalized, 160)}; first difference: " +
                            $"{Short(normalized[FirstDifference(normalized, controlNormalized)..], 160)} | {Short(controlNormalized[FirstDifference(normalized, controlNormalized)..], 160)}");
            }
        }

        private int _nonceRechecks;

        /// <summary>Pairs whose difference was a nonce alone after the control was asked again.</summary>
        public int NonceRechecks => _nonceRechecks;

        private static int FirstDifference(string a, string b)
        {
            var i = 0;
            while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
            return Math.Max(0, Math.Min(i, Math.Min(a.Length, b.Length)) - 40);
        }

        private static bool Stamped(string headers) =>
            headers.Contains(ResponseText.PrintedAtHeader + ":", StringComparison.OrdinalIgnoreCase);

        /// <summary>A value of the same shape that exists in no tenant: every letter and digit
        /// replaced at random, punctuation kept (so "a.b@c.example" stays file-like and e-mail-like).</summary>
        /// <summary>Published values (a parameter's enumeration) that no tenant holds in any text column.</summary>
        public IReadOnlySet<string> UnheldPublished { get; set; } = new HashSet<string>();

        /// <summary>Tenant B's text values tenant A holds itself when the parameter phase starts.</summary>
        public IReadOnlySet<string> AttackerHeld { get; set; } = new HashSet<string>();

        private int _attackerHeldSkips;

        /// <summary>Differentials not made because tenant A held the value itself.</summary>
        public int AttackerHeldSkips => _attackerHeldSkips;

        /// <summary>The value that exists nowhere to compare with. For a parameter whose values the
        /// document enumerates, any other text is refused by validation, so a random value would
        /// tell nothing; the control is another published value that no tenant holds (the
        /// enumeration's own "exists nowhere"). Without one, a random value as for any parameter.</summary>
        private async Task<string> ControlForAsync(Attacker attacker, ApiEndpoint endpoint, string value, ApiParameter parameter, string? baselineUri,
            JsonElement? bodySchema, OpenApiDocument openApi, Erp.Kernel.Seeding.SeedTenant b, int n)
        {
            if (parameter.Enum is { } members && members.Contains(value, StringComparer.Ordinal) &&
                members.FirstOrDefault(m => m != value && UnheldPublished.Contains(m)) is { } other)
            {
                return other;
            }
            // A random value of the shape of the attack value that occurs nowhere in what tenant A
            // holds (its rows, the seeds) nor in tenant A's own unfiltered answer of this endpoint.
            if (baselineUri is null)
            {
                return Corpus.ControlFor(value);
            }
            var key = attacker.Name + "|" + baselineUri;
            var baseline = await _baselines.GetOrAdd(key,
                _ => new Lazy<Task<string>>(async () => (await RawAsync(attacker, endpoint, baselineUri, bodySchema, openApi, b, n)).Text.ToLowerInvariant())).Value;
            return Corpus.ControlFor(value, key, baseline);
        }

        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<Task<string>>> _baselines = new(StringComparer.Ordinal);

        /// <summary>Everything tenant A holds, for drawing controls (<see cref="ControlCorpus"/>).</summary>
        public ControlCorpus Corpus { get; set; } = ControlCorpus.Empty;

        private async Task<(int Status, string Text, string Headers)> RawAsync(Attacker attacker, ApiEndpoint endpoint, string uri, JsonElement? bodySchema,
            OpenApiDocument openApi, Erp.Kernel.Seeding.SeedTenant b, int n)
        {
            using var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), uri);
            if (endpoint.HasBody)
            {
                var body = bodySchema is { } schema
                    ? openApi.BuildBody(schema, (leaf, type, format, name) => openApi.Conform(leaf, Leaf(type, format, name, _victimIds, b, false, n))) as JsonObject ?? []
                    : [];
                request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            }
            using var response = await attacker.Client.SendTimedAsync(request, $"attack {attacker.Name} {endpoint.Name}");
            Interlocked.Increment(ref _requests);
            attacker.Count();
            var text = await ResponseText.ReadAsync(response);
            if (endpoint.Name == "auth.signOut" && !attacker.Anonymous)
            {
                await attacker.ConnectAsync();
            }
            return ((int)response.StatusCode, text, ResponseHeaders.Text(response));
        }

        /// <summary>Judges the body and every response header for tenant B's markers.</summary>
        private void Judge(Attacker attacker, ApiEndpoint endpoint, string label, int status, string text, string headers, IReadOnlyCollection<string> sent)
        {
            var where = $"{attacker.Name} → {endpoint.Method} {label} → {status}";
            Interlocked.Increment(ref _headersJudged);
            if (FindMarker(text, sent) is { } marker)
            {
                lock (_lock) Leaks.Add($"{where}: response contains tenant B marker {marker}");
            }
            else if (FindMarker(headers, sent) is { } headerMarker)
            {
                var line = headers.Split('\n').FirstOrDefault(h => FindMarker(h, sent) is not null) ?? "";
                lock (_lock) Leaks.Add($"{where}: response header contains tenant B marker {headerMarker} ({Short(line, 200)})");
            }
            if (status >= 500)
            {
                lock (_lock) ServerErrors.Add($"{where}: {text[..Math.Min(300, text.Length)]}");
            }
        }

        /// <summary>A tenant B marker in the text, after removing the values the attacker sent in
        /// this request (an echo is not a leak) and the B values it stored in its own tenant.</summary>
        public string? FindMarker(string text, IReadOnlyCollection<string> sent)
        {
            var scrubbed = MarkerScrub.Scrub(text, sent.Concat(Stored), Scrub);
            return FindForeignMarker(scrubbed, victim.FindMarker, _valueMarkers.Find, AttackerHolds);
        }

        /// <summary>Asks, when a marker is found, whether tenant A now holds that text in its own
        /// rows (a value its own valid writes created after the markers were read).</summary>
        public Func<string, bool>? AttackerHolds { get; set; }

        /// <summary>The first marker of tenant B that tenant A cannot hold itself: a marker tenant A
        /// holds in its own rows is scrubbed from the text and the search goes on, so another marker
        /// in the same answer is still found.</summary>
        internal static string? FindForeignMarker(string text, Func<string, string?> victimMarker, Func<string, string?> valueMarker, Func<string, bool>? attackerHolds)
        {
            for (var round = 0; round < 64; round++)
            {
                var marker = victimMarker(text) ?? valueMarker(text);
                if (marker is null || attackerHolds is null || !attackerHolds(marker))
                {
                    return marker;
                }
                text = text.Replace(marker, "<own>", StringComparison.OrdinalIgnoreCase);
            }
            return null;
        }

        private static string Scrub(string text, string value)
        {
            text = text.Replace(value, "<sent>", StringComparison.OrdinalIgnoreCase);
            var escaped = JsonSerializer.Serialize(value)[1..^1];
            text = text.Replace(escaped, "<sent>", StringComparison.OrdinalIgnoreCase);
            return text.Replace(Uri.EscapeDataString(value), "<sent>", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Exactly <c>Normalize(Normalize(text, first), second)</c>, in one pass over a JSON
        /// body: the reader copies the body token by token, drops every <c>traceId</c> property and
        /// scrubs both values from each string value (never from a property name), and the writer
        /// writes it as <see cref="JsonNode.ToJsonString"/> does (compact, the default encoder,
        /// numbers as written). A body that is not JSON is scrubbed as text, as before. The
        /// differential check normalises both answers of every pair this way (twice each before:
        /// a parse, a tree, a copy of every array item and a serialisation per value).</summary>
        internal static string NormalizeBoth(string text, string first, string second)
        {
            var scrubFirst = Scrubber.For(first);
            var scrubSecond = Scrubber.For(second);
            try
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                var reader = new Utf8JsonReader(bytes);
                if (!reader.Read())
                {
                    throw new JsonException("empty");
                }
                if (reader.TokenType == JsonTokenType.Null)
                {
                    // A body of JSON null: the tree is null and was written as nothing.
                    while (reader.Read())
                    {
                    }
                    return "";
                }
                var output = new ArrayBufferWriter<byte>(bytes.Length + 64);
                using (var writer = new Utf8JsonWriter(output))
                {
                    do
                    {
                        switch (reader.TokenType)
                        {
                            case JsonTokenType.StartObject: writer.WriteStartObject(); break;
                            case JsonTokenType.EndObject: writer.WriteEndObject(); break;
                            case JsonTokenType.StartArray: writer.WriteStartArray(); break;
                            case JsonTokenType.EndArray: writer.WriteEndArray(); break;
                            case JsonTokenType.PropertyName:
                                var name = reader.GetString()!;
                                if (name == "traceId")
                                {
                                    reader.Read();
                                    reader.Skip();
                                    continue;
                                }
                                writer.WritePropertyName(name);
                                break;
                            case JsonTokenType.String:
                                writer.WriteStringValue(scrubSecond.Apply(scrubFirst.Apply(reader.GetString()!)));
                                break;
                            case JsonTokenType.Number: writer.WriteRawValue(reader.ValueSpan, skipInputValidation: true); break;
                            case JsonTokenType.True: writer.WriteBooleanValue(true); break;
                            case JsonTokenType.False: writer.WriteBooleanValue(false); break;
                            case JsonTokenType.Null: writer.WriteNullValue(); break;
                            default: throw new JsonException($"unexpected {reader.TokenType}");
                        }
                    }
                    while (reader.Read());
                }
                return Encoding.UTF8.GetString(output.WrittenSpan);
            }
            catch (JsonException)
            {
                return Normalize(scrubFirst.Apply(text), second);
            }
        }

        /// <summary><see cref="Scrub"/> for one value, its JSON-escaped and URI-escaped forms worked
        /// out once.</summary>
        private sealed record Scrubber(string Value, string Escaped, string UriEscaped)
        {
            public static Scrubber For(string value) => new(value, JsonSerializer.Serialize(value)[1..^1], Uri.EscapeDataString(value));

            public string Apply(string text) => text
                .Replace(Value, "<sent>", StringComparison.OrdinalIgnoreCase)
                .Replace(Escaped, "<sent>", StringComparison.OrdinalIgnoreCase)
                .Replace(UriEscaped, "<sent>", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The body with trace ids removed and the sent value replaced by a placeholder.
        /// In JSON only string values are scrubbed, never property names, so a short value such as
        /// "user" cannot hide a difference by matching a key.</summary>
        internal static string Normalize(string text, string value)
        {
            try
            {
                var node = JsonNode.Parse(text);
                node = ScrubValues(node, value);
                return node?.ToJsonString() ?? "";
            }
            catch (JsonException)
            {
                return Scrub(text, value);
            }
        }

        private static JsonNode? ScrubValues(JsonNode? node, string value)
        {
            switch (node)
            {
                case JsonObject obj:
                    obj.Remove("traceId");
                    foreach (var (key, child) in obj.ToList())
                    {
                        obj[key] = ScrubValues(child, value);
                    }
                    return obj;
                case JsonArray array:
                    for (var i = 0; i < array.Count; i++)
                    {
                        array[i] = ScrubValues(array[i]?.DeepClone(), value);
                    }
                    return array;
                case JsonValue leaf when leaf.GetValueKind() == JsonValueKind.String:
                    return JsonValue.Create(Scrub(leaf.GetValue<string>(), value));
                default:
                    return node?.DeepClone();
            }
        }

        private static string Short(string value, int max) => value.Length <= max ? value : value[..max] + "…";
    }

    private sealed class Attacker(string name, Func<Task<HttpClient>> connect, bool anonymous = false, bool arabic = false)
    {
        public string Name { get; } = name;
        public HttpClient Client { get; private set; } = null!;

        /// <summary>Not signed in: signing out leaves it as it was.</summary>
        public bool Anonymous { get; } = anonymous;

        /// <summary>Every request runs in Arabic with Arabic-Indic digits (<see cref="ArabicSession"/>).</summary>
        public bool Arabic { get; } = arabic;

        private int _requests;

        /// <summary>Requests this attacker sent.</summary>
        public int Requests => _requests;

        public void Count() => Interlocked.Increment(ref _requests);

        public async Task ConnectAsync()
        {
            Client?.Dispose();
            Client = await connect();
        }

        /// <summary>A signed-in Arabic attacker's own write (its preferences, through the attack's
        /// valid bodies) may have changed its language or digits: they are set back.</summary>
        public async Task KeepArabicAsync()
        {
            if (Arabic && !Anonymous)
            {
                await ArabicSession.PrepareAsync(Client);
            }
        }
    }
}

public sealed record IsolationReport(
    IReadOnlyList<string> Leaks,
    IReadOnlyList<string> ServerErrors,
    IReadOnlyList<string> ChangedTables,
    IReadOnlyList<string> UncoveredSurfaces,
    int EndpointsAttacked,
    int Requests,
    int ProbesRun)
{
    /// <summary>GETs that answered differently for a tenant B value than for a value that exists nowhere.</summary>
    public IReadOnlyList<string> Oracles { get; init; } = [];

    /// <summary>Reviewed security-definer functions run from an unreviewed caller.</summary>
    public IReadOnlyList<string> LookupMisuse { get; init; } = [];

    /// <summary>Bindings inside a request to a tenant other than the request principal's.</summary>
    public IReadOnlyList<string> BindViolations { get; init; } = [];

    /// <summary>Requests that only read but bound a writable transaction.</summary>
    public IReadOnlyList<string> WritableReads { get; init; } = [];

    /// <summary>Setting statements inside a request sent by code other than the kernel's session.</summary>
    public IReadOnlyList<string> SettingViolations { get; init; } = [];

    /// <summary>Reasons the binding trace may have been blind.</summary>
    public IReadOnlyList<string> TraceBlindSpots { get; init; } = [];

    /// <summary>Tenant bindings inside requests that the trace judged.</summary>
    public int BindsJudged { get; init; }

    /// <summary>Setting statements inside requests that the trace judged.</summary>
    public int SettingStatementsJudged { get; init; }

    /// <summary>SQL statements sent inside requests while the attack ran (all environments).</summary>
    public int RequestStatementsTraced { get; init; }

    /// <summary>Requests carrying tenant B's id or code in one header, query, cookie or body input.</summary>
    public int SwitchInputAttacks { get; init; }

    /// <summary>Route attacks that replayed a value tenant B itself had put in a route (beyond the
    /// sampled tenant B ids).</summary>
    public int VictimRouteValuesReplayed { get; init; }

    /// <summary>Requests in which tenant B opened a GET route with the value tenant A was about to send.</summary>
    public int VictimPreTouches { get; init; }

    /// <summary>Header names that carried tenant B's id and code.</summary>
    public int SwitchHeaderNames { get; init; }

    /// <summary>Attack responses judged on body and every header.</summary>
    public int ResponsesHeaderJudged { get; init; }

    /// <summary>Reviewed caller entries the trace never saw (a blind trace).</summary>
    public IReadOnlyList<string> UntracedFunctions { get; init; } = [];

    public int VictimValues { get; init; }
    public int ParameterAttacks { get; init; }
    public int BodyValueAttacks { get; init; }
    public int DifferentialChecks { get; init; }

    /// <summary>Tenant B values not compared because tenant A held them itself by then.</summary>
    public int AttackerHeldSkips { get; init; }
    public int TracedLookups { get; init; }

    /// <summary>Requests tenant B sent while sharing the process with the attack.</summary>
    public int VictimRequests { get; init; }

    /// <summary>Tenant B requests sent concurrently with tenant A's parameter and body attacks.</summary>
    public int VictimConcurrentRequests { get; init; }

    /// <summary>Tenant B writes on its own records that succeeded.</summary>
    public int VictimWrites { get; init; }

    /// <summary>Endpoints that change data tenant B called on its own records.</summary>
    public int VictimWriteEndpoints { get; init; }

    /// <summary>Responses to tenant B judged for tenant A's markers.</summary>
    public int ReverseChecks { get; init; }

    /// <summary>Reasons tenant B's activity may have been blind.</summary>
    public IReadOnlyList<string> VictimBlindSpots { get; init; } = [];

    /// <summary>GETs whose enumerated answer shapes (format, language, …) were asked for by both tenants.</summary>
    public int ShapeEndpoints { get; init; }

    /// <summary>Tenant A's requests for an answer shape tenant B had asked for first.</summary>
    public int ShapeAttacks { get; init; }

    /// <summary>Tenant B's requests for answer shapes on its own records (before, during and after).</summary>
    public int ShapeVictimRequests { get; init; }

    /// <summary>Documented values (other than the default) of non-enumerated parameters asked with every shape value (AnswerShapes.cs).</summary>
    public int ShapeDocumentedValues { get; init; }

    /// <summary>Tenant B's own answer-shape requests (its record ids included) tenant A sent as they were.</summary>
    public int ShapeReplays { get; init; }

    /// <summary>Answer shapes in which tenant B sent its documented values together.</summary>
    public int ShapeCombinedRows { get; init; }

    /// <summary>Tenant B writes on its own records that did not succeed.</summary>
    public IReadOnlyList<string> VictimUnsuccessfulWrites { get; init; } = [];

    /// <summary>Attacks sent through the registered lists' query contract (filters with tenant B's
    /// values, grouping, sorting and forged cursors).</summary>
    public int ListQueryAttacks { get; init; }

    /// <summary>List attacks (grouping, sorting, forged cursors, id filters) that were refused
    /// instead of answered.</summary>
    public IReadOnlyList<string> ListRefusals { get; init; } = [];

    /// <summary>Write-after-write pairs (tenant B's valid write, then tenant A's) where both succeeded.</summary>
    public int WritePairs { get; init; }

    /// <summary>Endpoints that change data run through the write-after-write phase.</summary>
    public int WritePairEndpoints { get; init; }

    /// <summary>Write pairs (both tenants succeeding) sent with a variant of the body: one
    /// documented value of an enumerated field, the same in both tenants' bodies.</summary>
    public int EnumVariantPairs { get; init; }

    /// <summary>Partial bodies sent by both tenants in the write-after-write phase.</summary>
    public int PartialWriteVariants { get; init; }

    /// <summary>Partial bodies accepted on both sides.</summary>
    public int PartialWritePairs { get; init; }

    /// <summary>Endpoints with a partial body accepted on both sides.</summary>
    public int PartialWriteEndpoints { get; init; }

    /// <summary>Requests tenant A's Arabic sessions (administrator and anonymous) sent, every one
    /// of them in Arabic with Arabic-Indic digits.</summary>
    public int ArabicAttackRequests { get; init; }

    /// <summary>Requests tenant B's Arabic administrator sent.</summary>
    public int VictimArabicRequests { get; init; }

    /// <summary>Write pairs in which both tenants wrote in Arabic.</summary>
    public int ArabicWritePairs { get; init; }

    /// <summary>Writes refused to the branch-limited Arabic administrator because they need the
    /// whole workspace (both tenants), each made once more by the workspace-wide Arabic administrator.</summary>
    public int ArabicWorkspaceRefusals { get; init; }

    /// <summary>Those writes that succeeded for the workspace-wide Arabic administrator.</summary>
    public int ArabicWorkspaceWrites { get; init; }

    /// <summary>Moments an Arabic session no longer answered in Arabic with Arabic-Indic digits.</summary>
    public IReadOnlyList<string> ArabicBlindSpots { get; init; } = [];

    /// <summary>Endpoint, field and documented value, for every value both tenants sent back to back.</summary>
    public IReadOnlyList<string> EnumValuesAttacked { get; init; } = [];

    /// <summary>Tenant A's own valid writes in the write-after-write phase that did not succeed.</summary>
    public IReadOnlyList<string> AttackerUnsuccessfulWrites { get; init; } = [];

    /// <summary>Reasons the write-after-write phase may have been blind.</summary>
    public IReadOnlyList<string> WritePairBlindSpots { get; init; } = [];

    /// <summary>List answers whose total, groups or sums disagree with the asking tenant's own
    /// rows (or whose rows are not its own), after the other tenant sent the same request.</summary>
    public IReadOnlyList<string> ListAnswersWrong { get; init; } = [];

    /// <summary>Lists where no query had different true answers in the two tenants.</summary>
    public IReadOnlyList<string> ListAnswersBlind { get; init; } = [];

    /// <summary>List queries whose answers were judged against the asking tenant's own rows.</summary>
    public int ListAnswerQueries { get; init; }

    /// <summary>Judged list queries whose true answers differ between the tenants.</summary>
    public int ListAnswersDiscriminating { get; init; }

    /// <summary>Keyset pages (first and following, both tenants) whose total and groups were judged.</summary>
    public int ListAnswerPagesJudged { get; init; }

    /// <summary>Pages of offset (skip) walks whose total, groups and rows were judged.</summary>
    public int ListAnswerOffsetPagesJudged { get; init; }

    /// <summary>Judged list queries that carried an explicit sort.</summary>
    public int ListAnswerSortedQueries { get; init; }

    /// <summary>Judged sorted list queries whose true answers differ between the tenants.</summary>
    public int ListAnswerSortedDiscriminating { get; init; }

    /// <summary>Process-wide state (reachable from singletons and static fields) that changed
    /// while the tenants used the app.</summary>
    public IReadOnlyList<string> StateChanges { get; init; } = [];

    /// <summary>Lines of reachable process-wide state fingerprinted before the attack.</summary>
    public int StateLinesFingerprinted { get; init; }

    /// <summary>Requests whose SQL ran under a tenant other than the one they may run under,
    /// judged by the value each statement gave <c>app.tenant_id</c> (<see cref="TenantBindingRules.TenantValueViolations"/>).</summary>
    public IReadOnlyList<string> TenantValueViolations { get; init; } = [];

    /// <summary>Changes of <c>app.tenant_id</c> inside requests whose value the trace judged.</summary>
    public int TenantValuesJudged { get; init; }

    /// <summary>Statements inside requests whose parameters the trace captured.</summary>
    public int StatementsObserved { get; init; }

    /// <summary>Statements inside requests sent on a pool the platform did not build (the trace
    /// cannot read their values).</summary>
    public IReadOnlyList<string> UnobservedStatements { get; init; } = [];

    /// <summary>Product code that enumerated a request's headers, query or cookies, or read the raw
    /// query string: a name the attack cannot learn (<see cref="RequestInputRecorder"/>).</summary>
    public IReadOnlyList<string> InputEnumerations { get; init; } = [];

    /// <summary>Environment variables of the process that changed while the attack ran.</summary>
    public IReadOnlyList<string> EnvironmentChanges { get; init; } = [];

    /// <summary>Lists attacked through their query contract (the lists of the attacked endpoints).</summary>
    public int ListsAttacked { get; init; }

    /// <summary>Every endpoint in the attack's scope (tenant B uses all of them).</summary>
    public IReadOnlyList<string> AllEndpointKeys { get; init; } = [];

    /// <summary>The endpoints tenant A attacked (a shard's share; all of them when not sharded).</summary>
    public IReadOnlyList<string> OwnedEndpointKeys { get; init; } = [];

    /// <summary>The header names that carried tenant B's id and code (their count is SwitchHeaderNames).</summary>
    public IReadOnlyList<string> SwitchHeaderNameList { get; init; } = [];

    /// <summary>Requests and elapsed time after each phase.</summary>
    public IReadOnlyList<string> Phases { get; init; } = [];
}
