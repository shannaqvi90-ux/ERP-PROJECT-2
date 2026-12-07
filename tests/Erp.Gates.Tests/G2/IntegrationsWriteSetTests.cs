using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Gates.Tests.Infrastructure;
using Erp.Testing;

namespace Erp.Gates.Tests.G2;

/// <summary>
/// G2, what integrations.deliveries.replay lets a request write. The generic write-set gate (<see cref="WriteSets"/>)
/// reaches every integrations endpoint but POST /api/integrations/deliveries/{id}/replay: a delivery can be replayed only
/// once it has finished, and deliveries are made by events (a change of a contact or a rate) and finished by a worker
/// the gate's workspace does not run, so the endpoint is listed in tests/Gates/write-set-unexercised.txt. This gate sends
/// it itself: a failed delivery exists (written to the database as the worker would leave it), a user holding exactly
/// integrations.deliveries.replay sends it again, and the audit trail must show one new delivery and the job that sends
/// it and nothing else, the original untouched; a user holding only the read permission, or only the permission to change
/// webhooks, is refused with nothing written.
/// </summary>
public sealed class IntegrationsWriteSetTests(IntegrationsWriteSetFixture fixture) : IClassFixture<IntegrationsWriteSetFixture>
{
    private ErpTestEnvironment Env => fixture.Env;

    [Fact]
    public async Task Replaying_a_finished_delivery_writes_one_new_delivery_and_its_job_and_changes_nothing_else()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var replayer = await UserHoldingAsync(admin, "iws.replayer", ["integrations.deliveries.replay"]);
        var (subscription, original) = await FailedDeliveryAsync(admin);

        var before = await LastAuditIdAsync();
        using var again = await replayer.PostAsync($"/api/integrations/deliveries/{original}/replay", null);
        var text = await again.Content.ReadAsStringAsync();
        Assert.True(again.StatusCode == HttpStatusCode.OK, text);
        var made = JsonDocument.Parse(text).RootElement.GetProperty("deliveryId").GetGuid();
        var writes = await WritesSinceAsync(before);
        Assert.NotEmpty(writes);
        var problems = writes.Where(w => !(w.Table == "integrations.webhook_delivery_log" && w.Action == "insert" && w.Record == made) && !(w.Table == "jobs.jobs" && w.Action == "insert"))
            .Select(w => $"wrote {w.Action} {w.Table} {w.Record} ({string.Join(", ", w.Columns)}) outside the write set of integrations.deliveries.replay (a new delivery and the job that sends it)").ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.Contains(writes, w => w.Table == "integrations.webhook_delivery_log" && w.Action == "insert" && w.Record == made);
        Assert.Contains(writes, w => w.Table == "jobs.jobs" && w.Action == "insert");
        // The original stays as it was, and the new one names it.
        await using var admin2 = await Env.OpenAdminAsync();
        Assert.Equal("failed", await DbCatalog.ScalarAsync<string>(admin2, $"SELECT status FROM integrations.webhook_delivery_log WHERE id = '{original}'"));
        Assert.Equal(original, await DbCatalog.ScalarAsync<Guid>(admin2, $"SELECT replay_of FROM integrations.webhook_delivery_log WHERE id = '{made}'"));
        _ = subscription;
    }

    [Fact]
    public async Task A_reader_and_a_user_who_may_only_change_webhooks_cannot_replay_a_delivery()
    {
        using var admin = await Env.SignInAsync(Env.Email(Env.TenantA, "admin"));
        using var reader = await UserHoldingAsync(admin, "iws.reader", ["integrations.deliveries.read"]);
        using var changer = await UserHoldingAsync(admin, "iws.changer", ["integrations.webhooks.update", "integrations.deliveries.read"]);
        var (_, original) = await FailedDeliveryAsync(admin);
        var before = await LastAuditIdAsync();
        foreach (var client in new[] { reader, changer })
        {
            using var refused = await client.PostAsync($"/api/integrations/deliveries/{original}/replay", null);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }
        Assert.Empty(await WritesSinceAsync(before));
    }

    /// <summary>A subscription of tenant A and a delivery of it that failed after its tries, as the worker leaves one.</summary>
    private async Task<(Guid Subscription, Guid Delivery)> FailedDeliveryAsync(HttpClient admin)
    {
        using var made = await admin.PostAsJsonAsync("/api/integrations/webhooks", new
        {
            webhookName = $"iws {Guid.NewGuid():N}", url = "https://hooks.example.com/iws", events = new[] { "integrations.webhook.ping" }, isActive = true,
        });
        Assert.True(made.StatusCode == HttpStatusCode.Created, await made.Content.ReadAsStringAsync());
        var subscription = (await made.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var delivery = Guid.CreateVersion7();
        await using var owner = await Env.OpenAdminAsync();
        await using var insert = new Npgsql.NpgsqlCommand("""
            INSERT INTO integrations.webhook_delivery_log (id, tenant_id, subscription_id, event_id, event_type, record_type, record_id, payload, status, attempts, last_status_code, last_error)
            VALUES (@id, @tenant, @subscription, @event, 'integrations.webhook.ping', 'integrations.webhook', @subscription, '{"id":"e"}'::jsonb, 'failed', 8, 503, 'http503')
            """, owner);
        insert.Parameters.AddWithValue("id", delivery);
        insert.Parameters.AddWithValue("tenant", Env.TenantA.Id);
        insert.Parameters.AddWithValue("subscription", subscription);
        insert.Parameters.AddWithValue("event", Guid.CreateVersion7());
        await insert.ExecuteNonQueryAsync();
        return (subscription, delivery);
    }

    private async Task<HttpClient> UserHoldingAsync(HttpClient admin, string local, string[] permissions)
    {
        using var role = await admin.PostAsJsonAsync("/api/identity/roles", new { nameEn = $"Role {local}", nameAr = $"دور {local}", permissions });
        Assert.True(role.StatusCode == HttpStatusCode.Created, await role.Content.ReadAsStringAsync());
        var roleId = (await role.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var user = await admin.PostAsJsonAsync("/api/identity/users", new
        {
            email = $"{local}@{Env.TenantA.EmailDomain}", displayName = local, language = "en", password = ErpTestEnvironment.Password, mustChangePassword = false,
            roleIds = new[] { roleId },
        });
        Assert.True(user.StatusCode == HttpStatusCode.Created, await user.Content.ReadAsStringAsync());
        var userId = (await user.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var access = await admin.GetFromJsonAsync<JsonElement>($"/api/tenancy/access/{userId}");
        var given = access.GetProperty("options").EnumerateArray()
            .Select(o => new { companyId = o.GetProperty("id").GetGuid(), allBranches = true, branchIds = Array.Empty<Guid>() }).ToList();
        using var put = await admin.PutAsJsonAsync($"/api/tenancy/access/{userId}", new { companies = given, version = access.GetProperty("version").GetUInt32() });
        Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
        return await Env.SignInAsync($"{local}@{Env.TenantA.EmailDomain}");
    }

    private async Task<long> LastAuditIdAsync()
    {
        await using var owner = await Env.OpenAdminAsync();
        return await DbCatalog.ScalarAsync<long>(owner, "SELECT COALESCE(max(id), 0) FROM audit.entries");
    }

    private async Task<List<(string Table, string Action, Guid? Record, string[] Columns)>> WritesSinceAsync(long after)
    {
        await using var owner = await Env.OpenAdminAsync();
        return await DbCatalog.ReadAsync(owner,
            "SELECT table_schema || '.' || table_name, action, record_id, ARRAY(SELECT jsonb_object_keys(changes) ORDER BY 1) FROM audit.entries WHERE id > @after ORDER BY id",
            r => (r.GetString(0), r.GetString(1), r.IsDBNull(2) ? (Guid?)null : r.GetGuid(2), r.GetFieldValue<string[]>(3)), ("after", after));
    }
}

/// <summary>Its own environment: the gate makes webhooks and deliveries of tenant A.</summary>
public sealed class IntegrationsWriteSetFixture : IAsyncLifetime
{
    public ErpTestEnvironment Env { get; private set; } = null!;

    public async ValueTask InitializeAsync() => Env = await ErpTestEnvironment.StartGateAsync();

    public async ValueTask DisposeAsync() => await Env.DisposeAsync();
}

/// <summary>
/// What makes the generic write-set gate (<see cref="WriteSets"/>) reach the webhook deliveries of record events. The gate
/// profile's seeded webhooks ask only for the exchange-rate and test events (p15 round 2: the attacks write contacts too often
/// for every contact change to bring a delivery, a job and their audit entries), so in the write-set gate's own workspace a
/// webhook of tenant A asks for every event any module publishes: then each request that publishes one (a contact created,
/// changed, archived or restored, a rate created, changed or removed) writes its deliveries and their jobs where the gate sees
/// them, and the reviewed write sets of tests/Gates/permission-write-sets.txt must name them. Only this workspace has it; the
/// attacks' workspaces keep the gate seed.
/// </summary>
public static class WriteSetWebhooks
{
    public static async Task SubscribeToEveryEventAsync(ErpTestEnvironment env)
    {
        using var admin = await env.SignInAsync(env.Email(env.TenantA, "admin"));
        var events = (await admin.GetFromJsonAsync<JsonElement>("/api/integrations/webhooks/events")).EnumerateArray()
            .Select(e => e.GetProperty("key").GetString()!).ToArray();
        Assert.Contains("contacts.contact.created", events);
        Assert.Contains("contacts.contact.archived", events);
        Assert.Contains("currency.rate.created", events);
        // Written as the seed writes its webhooks (no request of the run makes it, and an address under .example is never
        // looked up): https, tenant A's own, every event key the product registers.
        await using var owner = await env.OpenAdminAsync();
        await using var insert = new Npgsql.NpgsqlCommand("""
            INSERT INTO integrations.webhook_subscriptions (id, tenant_id, name, url, events, is_active, secret_version)
            VALUES (@id, @tenant, 'Write-set gate: every event', @url, @events, true, 1)
            """, owner);
        insert.Parameters.AddWithValue("id", Guid.CreateVersion7());
        insert.Parameters.AddWithValue("tenant", env.TenantA.Id);
        insert.Parameters.AddWithValue("url", $"https://write-sets.{env.TenantA.Code}.example/erp-hooks");
        insert.Parameters.AddWithValue("events", events);
        await insert.ExecuteNonQueryAsync();
    }
}
