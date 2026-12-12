using System.Reflection;
using System.Text.Json;
using Erp.Gates.Tests.Infrastructure;
using Erp.Kernel.Modules;
using Erp.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Gates.Tests.G1;

/// <summary>
/// One share of the G1 HTTP attack. Tenant A attacks the endpoints of its share (every phase, in
/// the same order as the whole attack); tenant B uses every endpoint in every share, before, between
/// and concurrently with tenant A's requests, so what the process holds when tenant A attacks is
/// the same whatever the share. The shares are disjoint and together are every endpoint in scope;
/// <see cref="HttpAttackJudge"/> refuses a set of results that are not (a share missing, an endpoint
/// in two shares or in none). Each share runs in an environment of its own (a database of its own;
/// ./erp verify runs each in a test process of its own), so the shares run side by side.
/// </summary>
public sealed class AttackShard
{
    /// <summary>How many shares the gate's HTTP attack is cut into. ./erp verify (build/verify-inside.sh)
    /// starts this many test processes; the judge refuses a different count.</summary>
    public const int GateCount = 4;

    public AttackShard(int index, int count, IReadOnlySet<string> ownedKeys)
    {
        Index = index;
        Count = count;
        OwnedKeys = ownedKeys;
    }

    public int Index { get; }

    public int Count { get; }

    public IReadOnlySet<string> OwnedKeys { get; }

    public bool Owns(ApiEndpoint endpoint) => OwnedKeys.Contains(endpoint.Key);

    /// <summary>
    /// The endpoints that go together: those of one family are in one share, because the write pairs
    /// of one depend on the pairs of another (a job is cancelled by one before another may run it
    /// again; a record is created by one for another to save or delete, in the order the inventory
    /// lists them). A family is the endpoints under the path before the first route parameter:
    /// <c>/api/jobs/jobs</c> for the jobs, a job's route and its cancel, rerun and output;
    /// <c>/api/lists/contacts.contacts/views</c> for a list's saved views.
    /// </summary>
    /// <summary>The family of a request path (query stripped): the segments before the first one that is
    /// an id (a number or a GUID), so a log of requests can be summed by family.</summary>
    public static string FamilyOfPath(string pathAndQuery)
    {
        var path = pathAndQuery.Split('?', 2)[0];
        var kept = new List<string>();
        foreach (var segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (Guid.TryParse(segment, out _) || segment.All(char.IsDigit))
            {
                break;
            }
            kept.Add(segment);
        }
        return "/" + string.Join('/', kept);
    }

    /// <summary>
    /// What each heavy family costs, in seconds of request time of tenant A's attack (the requests labelled
    /// attack, list and own in <see cref="RequestLog.DescribeByFamily"/>; tenant B's requests, labelled GET
    /// and tenant, run in every share for as long as the share runs, so they follow a share's length and
    /// are not a family's cost). Round 28 (owner decision #83: the dotnet stage spread over the 32-thread
    /// machine) measured it again from the four shares of both of p00 r27's integration alone runs of
    /// 2026-12-10 (merge 9b9c9347; shares took 2,021 to 3,342 s, the fourth holding identity users, roles,
    /// companies, branches, jobs and currencies, 54 write endpoints and 5,094 to 5,610 s of tenant A's request
    /// time, against 2,416 to 4,859 s in the others): the mean of the two runs, every family at or above 60 s.
    /// Two families are weighted by what they added to their share's wall time rather than by their request
    /// time, fitted on the eight shares (wall = 300 s + 0.48 s per request second + 7 s per write endpoint):
    /// the audit log's list answers walk 700,000 rows one request at a time (0.82 s of wall per request
    /// second, so 1.7 times its 1,140 s), while the audit log report's requests overlap (0.38 s, so 0.78
    /// times its 2,870 s). Every other family is cheaper and takes its guessed weight (<see cref="Weight"/>)
    /// scaled by <see cref="GuessToSeconds"/>. A wrong entry makes one share slower, never a request
    /// missing: the judge still refuses an endpoint in no share or in two. Refresh it from a run's "tenant
    /// A's request seconds by endpoint family" lines when the product grows (the fit and the dealing it
    /// predicts are in docs/decisions/p00-foundation-round-28-dotnet-stage-spread-and-own-processor-time.md).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> MeasuredFamilySeconds = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["/api/reports/lists/audit.log"] = 2240,
        ["/api/audit/log"] = 1941,
        ["/api/numbering/sequences"] = 634,
        ["/api/identity/users"] = 577,
        ["/api/contacts/contacts"] = 549,
        ["/api/reports/lists/numbering.sequences"] = 514,
        ["/api/tenancy/companies"] = 418,
        ["/api/identity/roles"] = 373,
        ["/api/jobs/jobs"] = 356,
        ["/api/currency/currencies"] = 317,
        ["/api/tenancy/branches"] = 306,
        ["/api/reports/lists/contacts.contacts"] = 302,
        ["/api/importexport/contacts.contacts/imports"] = 262,
        ["/api/tenancy/access"] = 233,
        ["/api/customfields/fields"] = 185,
        ["/api/currency/rates"] = 169,
        ["/api/jobs/schedules"] = 165,
        ["/api/reports/run/identity.usersByRole"] = 155,
        ["/api/lists/jobs.jobs/views"] = 154,
        ["/api/lists/audit.log/views"] = 144,
        ["/api/lists/tenancy.companies/views"] = 143,
        ["/api/reports/lists/jobs.jobs"] = 141,
        ["/api/lists/identity.roles/views"] = 138,
        ["/api/reports/lists/tenancy.companies"] = 134,
        ["/api/reports/lists/tenancy.branches"] = 133,
        ["/api/reports/lists/currency.rates"] = 131,
        ["/api/reports/lists/customfields.fields"] = 122,
        ["/api/reports/run/identity.roleSummary"] = 117,
        ["/api/reports/lists/identity.users"] = 112,
        ["/api/reports/run/tenancy.branchDirectory"] = 106,
        ["/api/lists/contacts.contacts/views"] = 104,
        ["/api/reports/lists/tenancy.access"] = 102,
        ["/api/attachments/identity.users"] = 100,
        ["/api/lists/currency.currencies/views"] = 95,
        ["/api/lists/numbering.sequences/views"] = 94,
        ["/api/lists/tenancy.branches/views"] = 93,
        ["/api/lists/jobs.schedules/views"] = 93,
        ["/api/lists/jobs.jobs/shared-views"] = 92,
        ["/api/attachments/currency.currencies"] = 92,
        ["/api/identity/me/passkeys"] = 92,
        ["/api/reports/lists/identity.roles"] = 91,
        ["/api/attachments/tenancy.branches"] = 91,
        ["/api/lists/customfields.fields/views"] = 91,
        ["/api/lists/currency.rates/views"] = 90,
        ["/api/reports/lists/currency.currencies"] = 90,
        ["/api/attachments/numbering.sequences"] = 89,
        ["/api/lists/identity.users/views"] = 88,
        ["/api/lists/tenancy.access/views"] = 88,
        ["/api/lists/customfields.fields/shared-views"] = 87,
        ["/api/lists/tenancy.companies/shared-views"] = 86,
        ["/api/importexport/tenant-exports"] = 86,
        ["/api/reports/lists/jobs.schedules"] = 82,
        ["/api/currency/rates/lookup"] = 81,
        ["/api/audit/records"] = 74,
        ["/api/attachments/currency.currencies/files"] = 71,
        ["/api/attachments/identity.roles"] = 69,
        ["/api/attachments/tenancy.branches/files"] = 68,
        ["/api/attachments/numbering.sequences/files"] = 68,
        ["/api/attachments/contacts.contacts/files"] = 67,
        ["/api/attachments/identity.roles/files"] = 64,
        ["/api/attachments/identity.users/files"] = 64,
        ["/api/attachments/tenancy.companies"] = 64,
        ["/api/attachments/tenancy.companies/files"] = 64,
        ["/api/reports/run/tenancy.companyProfile"] = 64,
        ["/api/lists/contacts.contacts/shared-views"] = 60,
        // p15-api-docs' integration endpoints, not on this branch yet: measured in p15 r1b's integration
        // run of 2026-12-03 (round 25), kept so they are dealt by measure when p15 lands.
        ["/api/integrations/tokens"] = 240,
        ["/api/integrations/webhooks"] = 208,
        ["/api/reports/lists/integrations.deliveries"] = 198,
        ["/api/integrations/deliveries"] = 181,
        ["/api/lists/integrations.deliveries/views"] = 129,
        ["/api/lists/integrations.tokens/views"] = 118,
        ["/api/lists/integrations.webhooks/views"] = 116,
    };

    /// <summary>Measured seconds per tenth of a second of guessed weight, for the families
    /// <see cref="MeasuredFamilySeconds"/> does not list (the list views' families: guess 155 s, measured
    /// 190 to 265 s).</summary>
    public const double GuessToSeconds = 0.16;

    /// <summary>Request seconds a write endpoint adds in the write-after-write phase, on top of a measured
    /// family's attack seconds: that phase's requests are labelled by method (tenant A's writes) and by
    /// the family read (the read rounds after each write), so <see cref="MeasuredFamilySeconds"/> does not
    /// hold them. Round 25: the phase took 535 to 915 s of wall time per share for 30 to 40 write endpoints
    /// (about 21 s each, two tenants side by side).</summary>
    public const int WritePairSeconds = 25;

    public static string FamilyOf(ApiEndpoint endpoint)
    {
        var path = endpoint.Pattern;
        var parameter = path.IndexOf("/{", StringComparison.Ordinal);
        return parameter < 0 ? path.TrimEnd('/') : path[..parameter];
    }

    /// <summary>
    /// The share <paramref name="index"/> of <paramref name="count"/>: families are dealt out,
    /// heaviest first, to the share with the least weight so far (ties: the lower share), so the same
    /// inventory gives the same shares in every process. The weight is a rough guess of the time an
    /// endpoint costs (<see cref="Weight"/>); a bad guess makes one share slower, never a request
    /// missing.
    /// </summary>
    public static AttackShard For(int index, int count, IReadOnlyList<ApiEndpoint> endpoints, Func<ApiEndpoint, int>? weight = null)
    {
        var load = new int[count];
        var owned = new HashSet<string>(StringComparer.Ordinal);
        var families = endpoints.GroupBy(FamilyOf, StringComparer.Ordinal)
            .Select(g => (Family: g.Key,
                Weight: MeasuredFamilySeconds.TryGetValue(g.Key, out var seconds)
                    ? (seconds + WritePairSeconds * g.Count(e => e.Method != "GET")) * 10
                    : (int)(g.Sum(e => (weight ?? Weight)(e)) * GuessToSeconds * 10),
                Keys: g.Select(e => e.Key).ToList()))
            .OrderByDescending(f => f.Weight).ThenBy(f => f.Family, StringComparer.Ordinal);
        foreach (var family in families)
        {
            var target = 0;
            for (var i = 1; i < count; i++)
            {
                if (load[i] < load[target])
                {
                    target = i;
                }
            }
            load[target] += family.Weight;
            if (target == index)
            {
                owned.UnionWith(family.Keys);
            }
        }
        return new AttackShard(index, count, owned);
    }

    /// <summary>Tenths of a second an endpoint costs, roughly. Measured on one share of the attack
    /// (round 20, 65 endpoints, 3,989 s): the write-after-write phase took 1,456 s for 33 write
    /// endpoints (44 s each: tenant A and tenant B read everything after each of its variants),
    /// the list answers 1,343 s for 3 lists (450 s each: <see cref="ListWeight"/>), everything else
    /// about 1,200 s for the other 29 endpoints and the fixed part, the parameter attacks of a GET
    /// without a route being the larger part of it.</summary>
    public static int Weight(ApiEndpoint endpoint)
    {
        var get = endpoint.Method == "GET";
        var weight = get ? (endpoint.RouteParameters.Count == 0 ? 60 : 25) : 450;
        if (endpoint.HasBody)
        {
            weight += 60;
        }
        return weight;
    }

    /// <summary>What a registered list adds to the weight of its endpoint: the list answers judged
    /// for it (four runs, both tenants), its filters (330 values by six operators for a text column,
    /// the id sample for a reference column) and sorts with forged cursors.</summary>
    public static int ListWeight(Erp.Kernel.Lists.ListDefinition list) =>
        4000 + list.Columns.Sum(c => (c.Filterable ? (c.Type == Erp.Kernel.Lists.ListColumnType.Text ? 15 : 3) : 0) + (c.Sortable ? 2 : 0) + (c.Groupable ? 1 : 0));
}

/// <summary>What one share of the attack found, as plain numbers and lines (so it can be written to
/// a file by the process that ran it and read by the judge).</summary>
public sealed record ShardResult(int Index, int Count, Dictionary<string, int> Counters, Dictionary<string, string[]> Lists, string[] Phases)
{
    public static ShardResult From(int index, int count, IsolationReport report, IReadOnlyList<string> wholeTableReads)
    {
        var counters = new Dictionary<string, int>(StringComparer.Ordinal);
        var lists = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var property in typeof(IsolationReport).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            switch (property.GetValue(report))
            {
                case int n:
                    counters[property.Name] = n;
                    break;
                case IReadOnlyList<string> list when property.Name != nameof(IsolationReport.Phases):
                    lists[property.Name] = [.. list];
                    break;
            }
        }
        lists["WholeTableReads"] = [.. wholeTableReads];
        return new ShardResult(index, count, counters, lists, [.. report.Phases]);
    }

    public string FileName => FileNameFor(Index, Count);

    public static string FileNameFor(int index, int count) => $"g1-http-attack-shard-{index}-of-{count}.json";
}

/// <summary>Runs the shares of the HTTP attack, each once per process, and hands their results to
/// whoever asks (the share's own test and the judge).</summary>
public static class HttpAttackShards
{
    /// <summary>Where ./erp verify's test processes leave their shares' results (set by build/verify-inside.sh).
    /// When it is set the judge reads the results from there and never runs a share itself; when it
    /// is not (a plain <c>dotnet test</c>), a share nobody ran yet runs in the asking process.</summary>
    public const string DirectoryVariable = "ERP_GATE_SHARD_DIR";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Lazy<Task<ShardResult>>> Runs = new();

    public static string? Directory => Environment.GetEnvironmentVariable(DirectoryVariable) is { Length: > 0 } d ? d : null;

    public static Task<ShardResult> RunAsync(int index) =>
        Runs.GetOrAdd(index, i => new Lazy<Task<ShardResult>>(() => RunCoreAsync(i), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private static async Task<ShardResult> RunCoreAsync(int index)
    {
        SqlTrace.EnsureStarted();
        await using var env = await ErpTestEnvironment.StartGateAsync();
        await GatePreparation.PrepareAsync(env);
        // The shares are cut from the whole inventory (every endpoint the app exposes), the same in every process.
        var inventory = EndpointInventory.From(env.Factory.Services).ToList();
        var lists = env.Factory.Services.GetRequiredService<ModuleCatalog>().ListBindings
            .GroupBy(l => l.Definition.Endpoint).ToDictionary(g => g.Key, g => g.Sum(l => AttackShard.ListWeight(l.Definition)));
        var shard = AttackShard.For(index, AttackShard.GateCount, inventory,
            e => AttackShard.Weight(e) + (e.Method == "GET" ? lists.GetValueOrDefault(e.Pattern) : 0));
        IsolationReport report;
        try
        {
            report = await IsolationAttack.RunAsync(env, shard: shard);
        }
        catch (Exception e) when (e is not TimeoutException)
        {
            // A failure without a named request still lists the slowest requests seen before it.
            throw new InvalidOperationException($"{e.Message}\nSlowest requests seen before the failure:\n{RequestLog.Describe(20)}", e);
        }
        TestContext.Current.TestOutputHelper?.WriteLine($"Share {index + 1} of {AttackShard.GateCount}: slowest 20 requests of the attack (seconds, label, method, path):\n{RequestLog.Describe(20)}");
        TestContext.Current.TestOutputHelper?.WriteLine($"Share {index + 1} of {AttackShard.GateCount}: request seconds by endpoint family and label (both tenants):\n{RequestLog.DescribeByFamily(60)}");
        TestContext.Current.TestOutputHelper?.WriteLine($"Share {index + 1} of {AttackShard.GateCount}: tenant A's request seconds by endpoint family, every family:\n{RequestLog.DescribeAttackerFamilies()}");
        foreach (var phase in report.Phases)
        {
            TestContext.Current.TestOutputHelper?.WriteLine(phase);
        }
        // No request reads figures that describe whole tables, every tenant's rows together
        // (statistics, pg_class estimates, EXPLAIN): critic p05 round 9, plant L12.
        var result = ShardResult.From(index, AttackShard.GateCount, report, SqlTrace.WholeTableReadsFor(env));
        if (Directory is { } directory)
        {
            System.IO.Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, result.FileName);
            var temporary = path + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(result));
            File.Move(temporary, path, overwrite: true);
        }
        return result;
    }

    /// <summary>The results of every share: read from the verify's directory, or (no directory) run
    /// here. With a directory, a share that left no result is a failure, not something to run again.</summary>
    public static async Task<(IReadOnlyList<ShardResult> Results, IReadOnlyList<string> Missing)> AllAsync()
    {
        var results = new List<ShardResult>();
        var missing = new List<string>();
        for (var i = 0; i < AttackShard.GateCount; i++)
        {
            if (Directory is { } directory)
            {
                var path = Path.Combine(directory, ShardResult.FileNameFor(i, AttackShard.GateCount));
                if (!File.Exists(path))
                {
                    missing.Add($"share {i + 1} of {AttackShard.GateCount} left no result ({path}): its test did not finish");
                    continue;
                }
                results.Add(JsonSerializer.Deserialize<ShardResult>(await File.ReadAllTextAsync(path))!);
            }
            else
            {
                results.Add(await RunAsync(i));
            }
        }
        return (results, missing);
    }
}

/// <summary>
/// The verdict on the whole HTTP attack from its shares' results: every check the unsharded attack
/// made, on the shares' lines put together (nothing may be found in any share) and on the shares'
/// numbers added up (the ratchet minimums), plus the proof that the shares are the whole attack.
/// </summary>
public static class HttpAttackJudge
{
    /// <summary>Counters that describe what tenant B did in every share or what the process holds
    /// whatever the share, not what tenant A attacked: adding them up would count the same thing once
    /// per share, so every share must reach the minimum itself.</summary>
    private static readonly HashSet<string> EveryShare = new(StringComparer.Ordinal)
    {
        nameof(IsolationReport.VictimValues),
        nameof(IsolationReport.VictimWriteEndpoints),
        nameof(IsolationReport.StateLinesFingerprinted),
    };

    public static bool IsEveryShareCounter(string name) => EveryShare.Contains(name);

    public static List<string> Failures(IReadOnlyList<ShardResult> results, IReadOnlyList<string> missing)
    {
        var failures = new List<string>(missing);
        void Check(bool condition, string message)
        {
            if (!condition)
            {
                failures.Add(message);
            }
        }
        // The shares are the whole attack: all of them, each once, cutting the same inventory into
        // disjoint parts that together are every endpoint.
        Check(results.Count == AttackShard.GateCount && missing.Count == 0,
            $"{results.Count} of the {AttackShard.GateCount} shares of the attack reported");
        Check(results.Select(r => r.Index).Order().SequenceEqual(results.Select(r => r.Index).Distinct().Order()) &&
              results.All(r => r.Count == AttackShard.GateCount), "the shares do not agree on how many there are");
        if (results.Count == 0)
        {
            return failures;
        }
        var whole = results[0].Lists[nameof(IsolationReport.AllEndpointKeys)];
        Check(results.All(r => r.Lists[nameof(IsolationReport.AllEndpointKeys)].SequenceEqual(whole)), "the shares did not see the same endpoints");
        var owned = results.SelectMany(r => r.Lists[nameof(IsolationReport.OwnedEndpointKeys)]).ToList();
        Check(owned.Count == owned.Distinct(StringComparer.Ordinal).Count(),
            "endpoints attacked by two shares: " + string.Join(", ", owned.GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).Take(10)));
        Check(owned.ToHashSet(StringComparer.Ordinal).SetEquals(whole),
            "endpoints no share attacked: " + string.Join(", ", whole.Except(owned).Take(10)));

        int Count(string name) => IsEveryShareCounter(name)
            ? results.Min(r => r.Counters.GetValueOrDefault(name))
            : results.Sum(r => r.Counters.GetValueOrDefault(name));
        void CheckAtLeast(string property, string key)
        {
            var value = Count(property);
            if (value < Ratchet.Min(key))
            {
                failures.Add($"{key}: {value}{(IsEveryShareCounter(property) ? " (the least of the shares)" : $" (the {results.Count} shares added up)")}; ratchet minimum {Ratchet.Min(key)}");
            }
        }
        var union = (string name) => results.SelectMany(r => r.Lists.GetValueOrDefault(name) ?? []).Distinct(StringComparer.Ordinal).Count();

        // Every check runs and every failing one is reported together: a plant caught by one
        // check must not hide whether the others (list answers, process state) caught it too.
        failures.AddRange(ShareFailures(results));
        CheckAtLeast(nameof(IsolationReport.TenantValuesJudged), "g1.tenantValuesJudged");
        CheckAtLeast(nameof(IsolationReport.StatementsObserved), "g1.statementsObserved");
        CheckAtLeast(nameof(IsolationReport.BindsJudged), "g1.tenantBindsJudged");
        CheckAtLeast(nameof(IsolationReport.SwitchInputAttacks), "g1.switchInputAttacks");
        var headerNames = union(nameof(IsolationReport.SwitchHeaderNameList));
        Check(headerNames >= Ratchet.Min("g1.switchHeaderNames"), $"g1.switchHeaderNames: {headerNames} (the names of all shares); ratchet minimum {Ratchet.Min("g1.switchHeaderNames")}");
        CheckAtLeast(nameof(IsolationReport.ResponsesHeaderJudged), "g1.responsesHeaderJudged");
        CheckAtLeast(nameof(IsolationReport.EndpointsAttacked), "g1.endpointsAttacked");
        CheckAtLeast(nameof(IsolationReport.VictimRouteValuesReplayed), "g1.victimRouteValuesReplayed");
        CheckAtLeast(nameof(IsolationReport.VictimPreTouches), "g1.victimPreTouches");
        CheckAtLeast(nameof(IsolationReport.Requests), "g1.attackRequests");
        CheckAtLeast(nameof(IsolationReport.ProbesRun), "g1.isolationProbes");
        CheckAtLeast(nameof(IsolationReport.VictimValues), "g1.victimValues");
        CheckAtLeast(nameof(IsolationReport.ParameterAttacks), "g1.parameterAttacks");
        CheckAtLeast(nameof(IsolationReport.BodyValueAttacks), "g1.bodyValueAttacks");
        CheckAtLeast(nameof(IsolationReport.DifferentialChecks), "g1.differentialChecks");
        CheckAtLeast(nameof(IsolationReport.TracedLookups), "g1.tracedLookups");
        CheckAtLeast(nameof(IsolationReport.VictimRequests), "g1.victimRequests");
        CheckAtLeast(nameof(IsolationReport.VictimConcurrentRequests), "g1.victimConcurrentRequests");
        CheckAtLeast(nameof(IsolationReport.VictimWrites), "g1.victimWrites");
        CheckAtLeast(nameof(IsolationReport.ReverseChecks), "g1.reverseChecks");
        CheckAtLeast(nameof(IsolationReport.VictimWriteEndpoints), "g1.victimWriteEndpoints");
        // Write after write: tenant A's own valid writes, each right after tenant B's, succeeded
        // (a refused write never reaches the code that could hand on tenant B's state).
        CheckAtLeast(nameof(IsolationReport.WritePairs), "g1.writePairs");
        CheckAtLeast(nameof(IsolationReport.WritePairEndpoints), "g1.writePairEndpoints");
        // Every documented value of every enumerated body field (language ar, numerals arab, ...)
        // was sent by both tenants back to back, not only the first one.
        var enumValues = union(nameof(IsolationReport.EnumValuesAttacked));
        Check(enumValues >= Ratchet.Min("g1.enumValuesAttacked"), $"g1.enumValuesAttacked: {enumValues}; ratchet minimum {Ratchet.Min("g1.enumValuesAttacked")}");
        CheckAtLeast(nameof(IsolationReport.EnumVariantPairs), "g1.enumVariantWritePairs");
        // Partial bodies (critic p04 round 11): every field a client may leave out was left out by
        // both tenants, right after the other wrote the whole body.
        CheckAtLeast(nameof(IsolationReport.PartialWriteVariants), "g1.partialWriteVariants");
        CheckAtLeast(nameof(IsolationReport.PartialWritePairs), "g1.partialWritePairs");
        CheckAtLeast(nameof(IsolationReport.PartialWriteEndpoints), "g1.partialWriteEndpoints");
        // The Arabic side of every session (critic p04 round 4): tenant A attacks and tenant B
        // uses the app in Arabic with Arabic-Indic digits too, and both stayed Arabic throughout.
        CheckAtLeast(nameof(IsolationReport.ArabicAttackRequests), "g1.arabicAttackRequests");
        CheckAtLeast(nameof(IsolationReport.VictimArabicRequests), "g1.victimArabicRequests");
        CheckAtLeast(nameof(IsolationReport.ArabicWritePairs), "g1.arabicWritePairs");
        CheckAtLeast(nameof(IsolationReport.ArabicWorkspaceWrites), "g1.arabicWorkspaceWideWrites");
        CheckAtLeast(nameof(IsolationReport.ListQueryAttacks), "g1.listQueryAttacks");
        var listsAttacked = Count(nameof(IsolationReport.ListsAttacked));
        Check(listsAttacked >= Ratchet.Min("rules.listsChecked"), $"{listsAttacked} lists attacked through their query contract (the shares added up); ratchet minimum {Ratchet.Min("rules.listsChecked")}");
        CheckAtLeast(nameof(IsolationReport.ListAnswerQueries), "g1.listAnswerQueries");
        CheckAtLeast(nameof(IsolationReport.ListAnswersDiscriminating), "g1.listAnswersDiscriminating");
        CheckAtLeast(nameof(IsolationReport.ListAnswerPagesJudged), "g1.listAnswerPagesJudged");
        CheckAtLeast(nameof(IsolationReport.ListAnswerOffsetPagesJudged), "g1.listAnswerOffsetPagesJudged");
        CheckAtLeast(nameof(IsolationReport.ListAnswerSortedQueries), "g1.listAnswerSortedQueries");
        CheckAtLeast(nameof(IsolationReport.ListAnswerSortedDiscriminating), "g1.listAnswerSortedDiscriminating");
        CheckAtLeast(nameof(IsolationReport.StateLinesFingerprinted), "g1.stateLinesFingerprinted");
        CheckAtLeast(nameof(IsolationReport.ShapeEndpoints), "g1.shapeEndpoints");
        CheckAtLeast(nameof(IsolationReport.ShapeAttacks), "g1.shapeAttacks");
        CheckAtLeast(nameof(IsolationReport.ShapeVictimRequests), "g1.shapeVictimRequests");
        CheckAtLeast(nameof(IsolationReport.ShapeDocumentedValues), "g1.shapeDocumentedValues");
        CheckAtLeast(nameof(IsolationReport.ShapeReplays), "g1.shapeReplays");
        CheckAtLeast(nameof(IsolationReport.ShapeCombinedRows), "g1.shapeCombinedRows");
        return failures;
    }

    /// <summary>The checks that need no other share: nothing found, nothing blind, in each share's own lines and numbers.</summary>
    public static List<string> ShareFailures(IReadOnlyList<ShardResult> results)
    {
        var failures = new List<string>();
        void Check(bool condition, string message)
        {
            if (!condition)
            {
                failures.Add(message);
            }
        }
        string[] Lines(string name) => [.. results.SelectMany(r => r.Lists.GetValueOrDefault(name) ?? [])];
        void Empty(string name, string what, int take)
        {
            var lines = Lines(name);
            Check(lines.Length == 0, $"{lines.Length} {what}:\n" + string.Join("\n", lines.Take(take)));
        }
        Empty(nameof(IsolationReport.Leaks), "leaks", 50);
        Empty(nameof(IsolationReport.Oracles), "answers that tell tenant B's values apart from values that exist nowhere", 30);
        Empty(nameof(IsolationReport.LookupMisuse), "reviewed cross-tenant lookups that ran from unreviewed callers", 50);
        Check(Lines(nameof(IsolationReport.ChangedTables)).Length == 0, "Tenant B rows changed during the attack in: " + string.Join(", ", Lines(nameof(IsolationReport.ChangedTables)).Distinct()));
        Empty(nameof(IsolationReport.ServerErrors), "server errors", 20);
        Check(Lines(nameof(IsolationReport.UncoveredSurfaces)).Length == 0, "Endpoint families without an isolation probe: " + string.Join(", ", Lines(nameof(IsolationReport.UncoveredSurfaces)).Distinct()));
        Check(Lines(nameof(IsolationReport.UntracedFunctions)).Length == 0, "The SQL trace never saw these reviewed functions run from their reviewed caller, so it may be blind: " + string.Join(", ", Lines(nameof(IsolationReport.UntracedFunctions)).Distinct()));
        Empty(nameof(IsolationReport.BindViolations), "requests that bound a tenant other than the signed-in session's", 30);
        Empty(nameof(IsolationReport.SettingViolations), "session settings changed by code other than the kernel's session", 30);
        Empty(nameof(IsolationReport.WritableReads), "requests that only read ran in a writable transaction", 30);
        Check(Lines(nameof(IsolationReport.TraceBlindSpots)).Length == 0, "The tenant binding trace may be blind: " + string.Join("; ", Lines(nameof(IsolationReport.TraceBlindSpots))));
        Empty(nameof(IsolationReport.TenantValueViolations), "requests whose SQL ran under a tenant other than the signed-in session's (judged by the value each statement set)", 30);
        Empty(nameof(IsolationReport.UnobservedStatements), "statements sent inside requests on a pool the platform did not build, whose tenant the gate cannot judge", 30);
        Empty(nameof(IsolationReport.InputEnumerations), "places where product code read request inputs by enumerating them (a name the attack cannot learn and send tenant B's id in)", 30);
        Check(Lines(nameof(IsolationReport.EnvironmentChanges)).Length == 0, "Process-wide environment variables changed during the attack:\n" + string.Join("\n", Lines(nameof(IsolationReport.EnvironmentChanges))));
        Empty("WholeTableReads", "requests that read figures that describe whole tables (every tenant's rows)", 20);
        Check(Lines(nameof(IsolationReport.VictimBlindSpots)).Length == 0, "Tenant B's concurrent activity may have been blind:\n" + string.Join("\n", Lines(nameof(IsolationReport.VictimBlindSpots))));
        // Every endpoint that changes data (other than signing in and out) succeeded for tenant B.
        Check(Lines(nameof(IsolationReport.VictimUnsuccessfulWrites)).Length == 0,
            "Tenant B's own writes must succeed so their handlers run to the end; these did not:\n" + string.Join("\n", Lines(nameof(IsolationReport.VictimUnsuccessfulWrites)).Distinct()));
        Check(Lines(nameof(IsolationReport.AttackerUnsuccessfulWrites)).Length == 0,
            "Tenant A's own writes in the write-after-write phase must succeed; these did not:\n" + string.Join("\n", Lines(nameof(IsolationReport.AttackerUnsuccessfulWrites))));
        Check(Lines(nameof(IsolationReport.WritePairBlindSpots)).Length == 0, "The write-after-write phase may have been blind:\n" + string.Join("\n", Lines(nameof(IsolationReport.WritePairBlindSpots))));
        Check(Lines(nameof(IsolationReport.ArabicBlindSpots)).Length == 0, "The Arabic sessions may have been blind:\n" + string.Join("\n", Lines(nameof(IsolationReport.ArabicBlindSpots))));
        // A write of a record every company shares, refused by design to the Arabic administrator
        // (limited to one branch in the gate seed), is made in Arabic by an administrator who works
        // in every company and branch, and every such write succeeded (p04 round 7, after p02
        // round 7's workspace-wide guard): its success path ran in Arabic for both tenants.
        foreach (var r in results)
        {
            var writes = r.Counters.GetValueOrDefault(nameof(IsolationReport.ArabicWorkspaceWrites));
            var refusals = r.Counters.GetValueOrDefault(nameof(IsolationReport.ArabicWorkspaceRefusals));
            Check(writes == refusals,
                $"Of {refusals} writes refused to the branch-limited Arabic administrator because they need the whole workspace, only {writes} succeeded for the workspace-wide Arabic administrator (share {r.Index + 1})");
        }
        Empty(nameof(IsolationReport.ListRefusals), "list attacks were refused, so the query never ran", 20);
        Empty(nameof(IsolationReport.ListAnswersWrong), "list answers that are not the asking tenant's own", 30);
        Check(Lines(nameof(IsolationReport.ListAnswersBlind)).Length == 0, "The list answer check may be blind:\n" + string.Join("\n", Lines(nameof(IsolationReport.ListAnswersBlind))));
        Empty(nameof(IsolationReport.StateChanges), "lines of process-wide state that changed while the tenants used the app", 30);
        return failures;
    }
}
