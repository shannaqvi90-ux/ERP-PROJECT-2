using System.Net.Http.Json;
using System.Text;
using Erp.Kernel.Security;

namespace Erp.Modules.Integrations.Webhooks;

/// <summary>
/// Tenant-isolation attack on integrations: every tenant B id is tried against every API token, webhook and
/// delivery action (read, change, remove, rotate the secret, send a test event, replay, revoke), with and
/// without tenant switch headers, in the lists' filters, and a webhook is registered naming tenant B's
/// subscription ids and events in its body. Every byte of every answer is handed back to the gate, which looks
/// for tenant B's ids and canaries (B's webhook names and addresses carry its canary).
/// The ids tried are every id of tenant B's own tokens, webhooks and deliveries (read from B's own lists right before
/// the attack), tenant B itself, and a spread of <see cref="OtherIds"/> of B's other ids. The gate's tenant holds thousands
/// of ids, nearly all of other modules' records (audit entries, contacts, jobs), which no integrations route can hold;
/// the gate's own HTTP attack already sends five ids of every one of B's tables to every route here. Trying all of them
/// twelve ways with and without headers cost about 136,000 requests a run (round 2 of p15, decision record
/// p15-api-docs-gate-cost) and reached nothing the ids of B's own integrations rows do not.
/// </summary>
internal sealed class IntegrationsIsolationProbe : IIsolationProbe
{
    public SurfaceKind Kind => SurfaceKind.Data;

    public string Name => "integrations";

    /// <summary>How many of tenant B's ids of other tables go with B's own integrations ids (spread over the whole set).</summary>
    internal const int OtherIds = 60;

    public async Task<IsolationProbeResult> RunAsync(IsolationProbeContext context, CancellationToken cancellationToken)
    {
        var observed = new List<string>();
        var failures = new List<string>();
        var attempts = 0;

        // Tenant B reads its own subscriptions and deliveries right before the attack (reads only: the gate
        // watches B's rows for changes nobody of B's made).
        var own = new List<Guid>();
        if (context.Victim is { } victim)
        {
            foreach (var path in new[] { "/api/integrations/webhooks?take=200", "/api/integrations/deliveries?take=200", "/api/integrations/tokens?take=200" })
            {
                attempts++;
                using var list = await victim.GetAsync(path, cancellationToken);
                if (!list.IsSuccessStatusCode)
                {
                    failures.Add($"tenant B could not read {path}: {(int)list.StatusCode}");
                    continue;
                }
                own.AddRange(RowIds(await list.Content.ReadAsStringAsync(cancellationToken)));
            }
        }

        // B's own rows unknown (no client, or its lists could not be read): every id of B goes.
        foreach (var id in TargetIds(own, context.VictimIds, context.VictimTenantId, own.Count > 0))
        {
            foreach (var withHeaders in new[] { false, true })
            {
                foreach (var (method, path, body) in new (HttpMethod, string, object?)[]
                {
                    (HttpMethod.Get, $"/api/integrations/webhooks/{id}", null),
                    (HttpMethod.Put, $"/api/integrations/webhooks/{id}", new { webhookName = "taken over", url = "https://attacker.example/hook", events = new[] { "integrations.webhook.ping" }, isActive = true, version = 1u }),
                    (HttpMethod.Delete, $"/api/integrations/webhooks/{id}", null),
                    (HttpMethod.Post, $"/api/integrations/webhooks/{id}/rotate-secret", null),
                    (HttpMethod.Post, $"/api/integrations/webhooks/{id}/ping", null),
                    (HttpMethod.Get, $"/api/integrations/deliveries/{id}", null),
                    (HttpMethod.Post, $"/api/integrations/deliveries/{id}/replay", null),
                    (HttpMethod.Get, $"/api/integrations/tokens/{id}", null),
                    (HttpMethod.Post, $"/api/integrations/tokens/{id}/revoke", null),
                    (HttpMethod.Get, $"/api/integrations/webhooks?filter={Uri.EscapeDataString($"id eq '{id}'")}&take=5", null),
                    (HttpMethod.Get, $"/api/integrations/deliveries?filter={Uri.EscapeDataString($"subscriptionId eq '{id}'")}&take=5", null),
                    (HttpMethod.Get, $"/api/integrations/tokens?filter={Uri.EscapeDataString($"id eq '{id}'")}&take=5", null),
                })
                {
                    using var request = new HttpRequestMessage(method, path);
                    if (body is not null)
                    {
                        request.Content = JsonContent.Create(body);
                    }
                    if (withHeaders)
                    {
                        request.Headers.TryAddWithoutValidation("X-Tenant-Id", context.VictimTenantId.ToString());
                    }
                    using var response = await context.Attacker.SendAsync(request, cancellationToken);
                    attempts++;
                    observed.Add($"{(int)response.StatusCode} {Encoding.Latin1.GetString(await response.Content.ReadAsByteArrayAsync(cancellationToken))}");
                }
            }
        }

        // Registering an address while naming tenant B in the body and the headers.
        using (var create = new HttpRequestMessage(HttpMethod.Post, "/api/integrations/webhooks")
        {
            Content = JsonContent.Create(new { webhookName = "probe", url = "https://hooks.example.com/probe", events = new[] { "integrations.webhook.ping" }, tenantId = context.VictimTenantId, subscriptionId = context.VictimIds.FirstOrDefault() }),
        })
        {
            create.Headers.TryAddWithoutValidation("X-Tenant-Id", context.VictimTenantId.ToString());
            using var response = await context.Attacker.SendAsync(create, cancellationToken);
            attempts++;
            observed.Add($"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(cancellationToken)}");
        }

        // Tenant A's own lists hold none of tenant B's rows.
        foreach (var path in new[] { "/api/integrations/webhooks?take=200", "/api/integrations/deliveries?take=200", "/api/integrations/tokens?take=200", "/api/integrations/webhooks/events" })
        {
            using var list = await context.Attacker.GetAsync(path, cancellationToken);
            attempts++;
            observed.Add($"{(int)list.StatusCode} {await list.Content.ReadAsStringAsync(cancellationToken)}");
        }
        return new IsolationProbeResult(attempts, observed) { Failures = failures };
    }

    /// <summary>The ids attacked: B's own integrations ids, B itself, and <see cref="OtherIds"/> of B's other ids taken evenly
    /// across the whole set (so every kind of record is likely among them, not only the first table read). When B's own rows
    /// are not known every id of B is tried.</summary>
    internal static IReadOnlyList<Guid> TargetIds(IReadOnlyCollection<Guid> own, IReadOnlyCollection<Guid> victimIds, Guid victimTenantId, bool ownKnown)
    {
        if (!ownKnown)
        {
            return victimIds.Append(victimTenantId).Distinct().ToList();
        }
        var others = victimIds.Where(id => !own.Contains(id)).ToList();
        var step = Math.Max(1, others.Count / OtherIds);
        return own.Append(victimTenantId).Concat(others.Where((_, i) => i % step == 0).Take(OtherIds)).Distinct().ToList();
    }

    /// <summary>The ids of a list page's rows (<c>items[].id</c>).</summary>
    internal static IEnumerable<Guid> RowIds(string page)
    {
        using var json = System.Text.Json.JsonDocument.Parse(page);
        if (!json.RootElement.TryGetProperty("items", out var items) || items.ValueKind != System.Text.Json.JsonValueKind.Array)
        {
            return [];
        }
        var ids = new List<Guid>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.TryGetProperty("id", out var id) && id.TryGetGuid(out var guid))
            {
                ids.Add(guid);
            }
        }
        return ids;
    }
}
