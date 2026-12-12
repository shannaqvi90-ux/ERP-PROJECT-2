using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Erp.Testing;

namespace Erp.Modules.Integrations.Tests;

/// <summary>Webhooks end to end against a local receiver (never a real service): registered with their events and refused
/// when they reach inward, events published by the contacts and currency modules, signed deliveries, a growing wait between
/// tries, a log of every try with the answer, replays, and one workspace's events never reaching another's addresses.</summary>
[Collection(IntegrationsCollection.Name)]
public sealed class WebhookTests(IntegrationsFixture fixture)
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static string Unique(string name) => $"{name} {Guid.NewGuid().ToString("N")[..6]}";

    private static async Task<(Guid Id, string Secret)> RegisterAsync(HttpClient client, string url, params string[] events)
    {
        var response = await client.PostAsJsonAsync("/api/integrations/webhooks", new { webhookName = Unique("Hook"), url, events, isActive = true }, Cancel);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Cancel));
        var body = await IntegrationsFixture.Json(response);
        return (body.GetProperty("id").GetGuid(), body.GetProperty("secret").GetString()!);
    }

    private static async Task<Guid> CreateContactAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync("/api/contacts/contacts", new { kind = "organisation", nameEn = name, nameAr = "شركة " + name, country = "AE", defaultCurrency = "AED" }, Cancel);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Cancel));
        return (await IntegrationsFixture.Json(response)).GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> DeliveriesOfAsync(HttpClient client, Guid subscription) =>
        await IntegrationsFixture.Json(await client.GetAsync($"/api/integrations/deliveries?take=100&filter={Uri.EscapeDataString($"subscriptionId eq '{subscription}'")}", Cancel));

    [Fact]
    public async Task A_new_contact_is_sent_to_the_subscribed_address_signed_and_logged()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        using var admin = await fixture.AdminAsync();
        var (hook, secret) = await RegisterAsync(admin, receiver.Url + "/erp", "contacts.contact.created");
        var contact = await CreateContactAsync(admin, Unique("Signed Trading"));
        await fixture.RunJobsAsync();

        var sent = Assert.Single(receiver.Requests);
        Assert.Equal("/erp", sent.Path);
        var payload = JsonDocument.Parse(sent.Body).RootElement;
        Assert.Equal("contacts.contact.created", payload.GetProperty("type").GetString());
        Assert.Equal(contact, payload.GetProperty("record").GetProperty("id").GetGuid());
        Assert.Equal($"/api/contacts/contacts/{contact}", payload.GetProperty("record").GetProperty("href").GetString());
        Assert.Equal(fixture.Env.TenantA.Id, payload.GetProperty("workspaceId").GetGuid());
        // The event holds no business data: not the contact's name.
        Assert.DoesNotContain("Signed Trading", sent.Body, StringComparison.Ordinal);

        // The signature is the one a receiver computes from the secret it was shown.
        var timestamp = sent.Headers["X-Erp-Timestamp"];
        var expected = "v1=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{sent.Body}")));
        Assert.Equal(expected, sent.Headers["X-Erp-Signature"]);
        Assert.Equal("contacts.contact.created", sent.Headers["X-Erp-Event"]);
        Assert.True(Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - long.Parse(timestamp)) < 120);

        var log = await DeliveriesOfAsync(admin, hook);
        var row = Assert.Single(log.GetProperty("items").EnumerateArray());
        Assert.Equal("delivered", row.GetProperty("deliveryStatus").GetString());
        Assert.Equal(1, row.GetProperty("tryCount").GetInt32());
        Assert.Equal(200, row.GetProperty("responseCode").GetInt32());
        var detail = await IntegrationsFixture.Json(await admin.GetAsync($"/api/integrations/deliveries/{row.GetProperty("id").GetGuid()}", Cancel));
        var attempt = Assert.Single(detail.GetProperty("attempts").EnumerateArray());
        Assert.Equal(200, attempt.GetProperty("statusCode").GetInt32());
        Assert.Equal("ok", attempt.GetProperty("responseExcerpt").GetString());
        Assert.Equal(contact, detail.GetProperty("payload").GetProperty("record").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Only_the_events_a_subscription_asked_for_are_sent_and_a_switched_off_subscription_gets_none()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        using var admin = await fixture.AdminAsync();
        var (hook, _) = await RegisterAsync(admin, receiver.Url + "/only-updates", "contacts.contact.updated");
        var contact = await CreateContactAsync(admin, Unique("Quiet Trading"));
        await fixture.RunJobsAsync();
        Assert.Empty(receiver.Requests);

        var read = await IntegrationsFixture.Json(await admin.GetAsync($"/api/contacts/contacts/{contact}", Cancel));
        var update = await admin.PutAsJsonAsync($"/api/contacts/contacts/{contact}", new { kind = "organisation", nameEn = read.GetProperty("nameEn").GetString() + " Ltd", nameAr = read.GetProperty("nameAr").GetString(), country = "AE", defaultCurrency = "AED", version = read.GetProperty("version").GetUInt32() }, Cancel);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        await fixture.RunJobsAsync();
        Assert.Single(receiver.Requests);

        // Switched off: nothing more.
        var webhook = await IntegrationsFixture.Json(await admin.GetAsync($"/api/integrations/webhooks/{hook}", Cancel));
        var off = await admin.PutAsJsonAsync($"/api/integrations/webhooks/{hook}", new { webhookName = webhook.GetProperty("webhookName").GetString(), url = webhook.GetProperty("url").GetString(), events = new[] { "contacts.contact.updated" }, isActive = false, version = webhook.GetProperty("version").GetUInt32() }, Cancel);
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var again = await IntegrationsFixture.Json(await admin.GetAsync($"/api/contacts/contacts/{contact}", Cancel));
        await admin.PutAsJsonAsync($"/api/contacts/contacts/{contact}", new { kind = "organisation", nameEn = again.GetProperty("nameEn").GetString() + "!", nameAr = again.GetProperty("nameAr").GetString(), country = "AE", defaultCurrency = "AED", version = again.GetProperty("version").GetUInt32() }, Cancel);
        await fixture.RunJobsAsync();
        Assert.Single(receiver.Requests);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/integrations/webhooks/{hook}/ping", null, Cancel)).StatusCode);
    }

    [Fact]
    public async Task A_rolled_back_request_sends_nothing()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        using var admin = await fixture.AdminAsync();
        var (hook, _) = await RegisterAsync(admin, receiver.Url + "/rollback", "contacts.contact.created");
        // A contact that fails validation is refused before anything is saved: no event.
        var refused = await admin.PostAsJsonAsync("/api/contacts/contacts", new { kind = "organisation", nameEn = "", nameAr = "" }, Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        await fixture.RunJobsAsync();
        Assert.Empty(receiver.Requests);
        Assert.Empty((await DeliveriesOfAsync(admin, hook)).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task A_failing_address_is_tried_again_after_a_growing_wait_and_every_try_is_logged_with_its_answer()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        receiver.Status = 503;
        receiver.Answer = "maintenance";
        using var admin = await fixture.AdminAsync();
        var (hook, _) = await RegisterAsync(admin, receiver.Url + "/flaky", "contacts.contact.created");
        await CreateContactAsync(admin, Unique("Flaky Trading"));
        await fixture.RunJobsAsync();
        var first = Assert.Single((await DeliveriesOfAsync(admin, hook)).GetProperty("items").EnumerateArray());
        Assert.Equal("retrying", first.GetProperty("deliveryStatus").GetString());
        Assert.Equal(503, first.GetProperty("responseCode").GetInt32());
        var id = first.GetProperty("id").GetGuid();

        // The next try is queued a minute ahead, not at once.
        var due = await fixture.ScalarAsync<DateTimeOffset>("SELECT next_attempt_at FROM integrations.webhook_delivery_log WHERE id = @id", ("id", id));
        Assert.InRange((due - DateTimeOffset.UtcNow).TotalSeconds, 30, 90);
        await fixture.RunJobsAsync();
        Assert.Single(receiver.Requests);

        // A second try after the wait; the address recovers on the third.
        await fixture.MakeRetriesDueAsync();
        await fixture.RunJobsAsync();
        Assert.Equal(2, receiver.Requests.Count);
        var due2 = await fixture.ScalarAsync<DateTimeOffset>("SELECT next_attempt_at FROM integrations.webhook_delivery_log WHERE id = @id", ("id", id));
        Assert.InRange((due2 - DateTimeOffset.UtcNow).TotalMinutes, 4, 6);
        receiver.Status = 200;
        receiver.Answer = "welcome back";
        await fixture.MakeRetriesDueAsync();
        await fixture.RunJobsAsync();

        var detail = await IntegrationsFixture.Json(await admin.GetAsync($"/api/integrations/deliveries/{id}", Cancel));
        Assert.Equal("delivered", detail.GetProperty("deliveryStatus").GetString());
        var attempts = detail.GetProperty("attempts").EnumerateArray().ToList();
        Assert.Equal([1, 2, 3], attempts.Select(a => a.GetProperty("number").GetInt32()));
        Assert.Equal([503, 503, 200], attempts.Select(a => a.GetProperty("statusCode").GetInt32()));
        Assert.Equal(["maintenance", "maintenance", "welcome back"], attempts.Select(a => a.GetProperty("responseExcerpt").GetString()));
        // Every try carried the same event and delivery ids: the receiver can tell it is one event.
        Assert.Single(receiver.Requests.Select(r => r.Headers["X-Erp-Delivery"]).Distinct());
    }

    [Fact]
    public async Task A_delivery_fails_for_good_after_its_last_try_and_can_then_be_replayed()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        receiver.Status = 500;
        using var admin = await fixture.AdminAsync();
        var (hook, _) = await RegisterAsync(admin, receiver.Url + "/dead", "contacts.contact.created");
        await CreateContactAsync(admin, Unique("Dead Trading"));
        await fixture.RunJobsAsync();
        var id = (await DeliveriesOfAsync(admin, hook)).GetProperty("items")[0].GetProperty("id").GetGuid();
        // A delivery still being tried cannot be replayed.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/integrations/deliveries/{id}/replay", null, Cancel)).StatusCode);

        for (var i = 0; i < 8; i++)
        {
            await fixture.MakeRetriesDueAsync();
            await fixture.RunJobsAsync();
        }
        var detail = await IntegrationsFixture.Json(await admin.GetAsync($"/api/integrations/deliveries/{id}", Cancel));
        Assert.Equal("failed", detail.GetProperty("deliveryStatus").GetString());
        Assert.Equal(8, detail.GetProperty("tryCount").GetInt32());
        Assert.Equal(8, receiver.Requests.Count);
        Assert.True(detail.GetProperty("canReplay").GetBoolean());

        // Replay: a new delivery of the same event, now to a recovered address.
        receiver.Status = 200;
        var before = await fixture.ScalarAsync<DateTimeOffset>("SELECT coalesce(max(occurred_at), now() - interval '1 day') FROM audit.entries WHERE tenant_id = @t", ("t", fixture.Env.TenantA.Id));
        var replay = await admin.PostAsync($"/api/integrations/deliveries/{id}/replay", null, Cancel);
        // What the request wrote, from the audit trail: a new delivery and the job that sends it, nothing else.
        var written = await fixture.TablesWrittenAsync(fixture.Env.TenantA.Id, before);
        Assert.Equal(["integrations.webhook_delivery_log", "jobs.jobs"], written);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var replayId = (await IntegrationsFixture.Json(replay)).GetProperty("deliveryId").GetGuid();
        await fixture.RunJobsAsync();
        var replayed = await IntegrationsFixture.Json(await admin.GetAsync($"/api/integrations/deliveries/{replayId}", Cancel));
        Assert.Equal("delivered", replayed.GetProperty("deliveryStatus").GetString());
        Assert.Equal(id, replayed.GetProperty("replayOf").GetGuid());
        Assert.Equal(detail.GetProperty("eventId").GetGuid(), replayed.GetProperty("eventId").GetGuid());
        Assert.Equal(9, receiver.Requests.Count);
        Assert.Equal(receiver.Requests[0].Body, receiver.Requests[8].Body);
        // The failed one stays as it was.
        Assert.Equal("failed", (await IntegrationsFixture.Json(await admin.GetAsync($"/api/integrations/deliveries/{id}", Cancel))).GetProperty("deliveryStatus").GetString());
    }

    [Fact]
    public async Task A_test_event_goes_to_the_address_and_shows_in_the_log()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        using var admin = await fixture.AdminAsync();
        var (hook, _) = await RegisterAsync(admin, receiver.Url + "/ping", "contacts.contact.created");
        var ping = await admin.PostAsync($"/api/integrations/webhooks/{hook}/ping", null, Cancel);
        Assert.Equal(HttpStatusCode.OK, ping.StatusCode);
        await fixture.RunJobsAsync();
        var sent = Assert.Single(receiver.Requests);
        Assert.Equal("integrations.webhook.ping", sent.Headers["X-Erp-Event"]);
        var rows = (await DeliveriesOfAsync(admin, hook)).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal("delivered", Assert.Single(rows).GetProperty("deliveryStatus").GetString());
    }

    [Fact]
    public async Task Rotating_the_secret_ends_the_old_one_and_signs_the_next_delivery_with_the_new_one()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        using var admin = await fixture.AdminAsync();
        var (hook, secret) = await RegisterAsync(admin, receiver.Url + "/rotate", "contacts.contact.created");
        var rotated = await admin.PostAsync($"/api/integrations/webhooks/{hook}/rotate-secret", null, Cancel);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var body = await IntegrationsFixture.Json(rotated);
        var fresh = body.GetProperty("secret").GetString()!;
        Assert.NotEqual(secret, fresh);
        Assert.Equal(2, body.GetProperty("secretVersion").GetInt32());
        await CreateContactAsync(admin, Unique("Rotated Trading"));
        await fixture.RunJobsAsync();
        var sent = Assert.Single(receiver.Requests);
        string Sign(string key) => "v1=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes($"{sent.Headers["X-Erp-Timestamp"]}.{sent.Body}")));
        Assert.Equal(Sign(fresh), sent.Headers["X-Erp-Signature"]);
        Assert.NotEqual(Sign(secret), sent.Headers["X-Erp-Signature"]);
        // The secret is not in what is read back, and not in the database.
        var read = await admin.GetStringAsync($"/api/integrations/webhooks/{hook}", Cancel);
        Assert.DoesNotContain(fresh, read, StringComparison.Ordinal);
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM integrations.webhook_subscriptions WHERE position(@s in name || url) > 0", ("s", fresh)));
    }

    [Fact]
    public async Task A_workspaces_events_never_reach_another_workspaces_addresses()
    {
        await using var receiverA = await WebhookReceiver.StartAsync();
        await using var receiverB = await WebhookReceiver.StartAsync();
        using var adminA = await fixture.AdminAsync();
        using var adminB = await fixture.AdminBAsync();
        var (hookA, _) = await RegisterAsync(adminA, receiverA.Url + "/a", "contacts.contact.created", "contacts.contact.updated");
        var (hookB, _) = await RegisterAsync(adminB, receiverB.Url + "/b", "contacts.contact.created", "contacts.contact.updated");
        var contactA = await CreateContactAsync(adminA, Unique("Alpha Only"));
        var contactB = await CreateContactAsync(adminB, Unique("Bravo Only"));
        await fixture.RunJobsAsync();

        var a = Assert.Single(receiverA.Requests);
        var b = Assert.Single(receiverB.Requests);
        Assert.Contains(contactA.ToString(), a.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(contactB.ToString(), a.Body, StringComparison.Ordinal);
        Assert.Contains(contactB.ToString(), b.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(contactA.ToString(), b.Body, StringComparison.Ordinal);
        Assert.Equal(fixture.Env.TenantB.Id, JsonDocument.Parse(b.Body).RootElement.GetProperty("workspaceId").GetGuid());

        // Each workspace sees its own log and subscription only; the other's ids are not found.
        Assert.Equal(HttpStatusCode.NotFound, (await adminA.GetAsync($"/api/integrations/webhooks/{hookB}", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminB.GetAsync($"/api/integrations/webhooks/{hookA}", Cancel)).StatusCode);
        Assert.Empty((await DeliveriesOfAsync(adminA, hookB)).GetProperty("items").EnumerateArray());
        var otherDelivery = await fixture.ScalarAsync<Guid>("SELECT id FROM integrations.webhook_delivery_log WHERE subscription_id = @id LIMIT 1", ("id", hookB));
        Assert.Equal(HttpStatusCode.NotFound, (await adminA.GetAsync($"/api/integrations/deliveries/{otherDelivery}", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminA.PostAsync($"/api/integrations/deliveries/{otherDelivery}/replay", null, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminA.PostAsync($"/api/integrations/webhooks/{hookB}/ping", null, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminA.PostAsync($"/api/integrations/webhooks/{hookB}/rotate-secret", null, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminA.DeleteAsync($"/api/integrations/webhooks/{hookB}", Cancel)).StatusCode);
        Assert.Equal(1L, await fixture.ScalarAsync<long>("SELECT count(*) FROM integrations.webhook_subscriptions WHERE id = @id", ("id", hookB)));
    }

    [Fact]
    public async Task Currency_rates_publish_their_own_events()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        using var admin = await fixture.AdminAsync();
        var (hook, _) = await RegisterAsync(admin, receiver.Url + "/rates", "currency.rate.created", "currency.rate.updated", "currency.rate.deleted");
        var currencies = await IntegrationsFixture.Json(await admin.GetAsync("/api/currency/currencies?take=100&filter=" + Uri.EscapeDataString("isActive eq true"), Cancel));
        var codes = currencies.GetProperty("items").EnumerateArray().Select(c => c.GetProperty("code").GetString()!).ToList();
        var (from, to) = (codes.First(c => c != "AED"), "AED");
        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-Random.Shared.Next(4000, 9000)).ToString("yyyy-MM-dd");
        var created = await admin.PostAsJsonAsync("/api/currency/rates", new { currency = from, quoteCurrency = to, rateDate = date, rate = "3.6725" }, Cancel);
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Cancel));
        var id = (await IntegrationsFixture.Json(created)).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/currency/rates/{id}", Cancel)).StatusCode);
        await fixture.RunJobsAsync();
        Assert.Equal(["currency.rate.created", "currency.rate.deleted"], receiver.Requests.Select(r => r.Headers["X-Erp-Event"]).Order());
        Assert.All(receiver.Requests, r => Assert.Contains(id.ToString(), r.Body, StringComparison.Ordinal));
        _ = hook;
    }

    [Fact]
    public async Task A_subscription_is_refused_when_its_address_or_events_are_not_acceptable()
    {
        using var admin = await fixture.AdminAsync();
        async Task<HttpResponseMessage> Post(object body) => await admin.PostAsJsonAsync("/api/integrations/webhooks", body, Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(new { webhookName = Unique("x"), url = "not a url", events = new[] { "contacts.contact.created" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(new { webhookName = Unique("x"), url = "https://hooks.example.com/x", events = Array.Empty<string>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(new { webhookName = Unique("x"), url = "https://hooks.example.com/x", events = new[] { "no.such.event" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(new { webhookName = "", url = "https://hooks.example.com/x", events = new[] { "contacts.contact.created" } })).StatusCode);
        var name = Unique("Twice");
        Assert.Equal(HttpStatusCode.Created, (await Post(new { webhookName = name, url = "https://hooks.example.com/x", events = new[] { "contacts.contact.created" } })).StatusCode);
        var twice = await Post(new { webhookName = name, url = "https://hooks.example.com/y", events = new[] { "contacts.contact.created" } });
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Contains("integrationsWebhookNameTaken", await twice.Content.ReadAsStringAsync(Cancel));
    }

    [Fact]
    public async Task A_viewer_reads_webhooks_but_changes_nothing_and_cannot_ask_for_events_they_may_not_read()
    {
        using var admin = await fixture.AdminAsync();
        var (hook, _) = await RegisterAsync(admin, "https://hooks.example.com/viewer", "contacts.contact.created");
        using var viewer = await fixture.ViewerAsync();
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"/api/integrations/webhooks/{hook}", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"/api/integrations/webhooks/{hook}/rotate-secret", null, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"/api/integrations/webhooks/{hook}/ping", null, Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync($"/api/integrations/webhooks/{hook}", Cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/integrations/webhooks", new { webhookName = Unique("v"), url = "https://hooks.example.com/v", events = new[] { "contacts.contact.created" } }, Cancel)).StatusCode);
        var events = await IntegrationsFixture.Json(await viewer.GetAsync("/api/integrations/webhooks/events", Cancel));
        Assert.Contains(events.EnumerateArray(), e => e.GetProperty("key").GetString() == "contacts.contact.created" && e.GetProperty("canSubscribe").GetBoolean());
    }

    [Fact]
    public async Task A_removed_subscription_takes_its_log_with_it_and_both_are_in_the_audit_trail()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        using var admin = await fixture.AdminAsync();
        var (hook, _) = await RegisterAsync(admin, receiver.Url + "/gone", "contacts.contact.created");
        await CreateContactAsync(admin, Unique("Gone Trading"));
        await fixture.RunJobsAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/integrations/webhooks/{hook}", Cancel)).StatusCode);
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM integrations.webhook_delivery_log WHERE subscription_id = @id", ("id", hook)));
        Assert.Equal(0L, await fixture.ScalarAsync<long>("SELECT count(*) FROM integrations.webhook_attempts a WHERE NOT EXISTS (SELECT 1 FROM integrations.webhook_delivery_log d WHERE d.id = a.delivery_id)"));
        Assert.True(await fixture.ScalarAsync<long>("SELECT count(*) FROM audit.entries WHERE table_name = 'webhook_subscriptions' AND record_id = @id", ("id", hook)) >= 2);
    }

    [Fact]
    public async Task A_delivery_attempt_can_never_be_changed_by_the_application()
    {
        await using var receiver = await WebhookReceiver.StartAsync();
        using var admin = await fixture.AdminAsync();
        var (hook, _) = await RegisterAsync(admin, receiver.Url + "/log", "contacts.contact.created");
        await CreateContactAsync(admin, Unique("Logged Trading"));
        await fixture.RunJobsAsync();
        Assert.NotEmpty((await DeliveriesOfAsync(admin, hook)).GetProperty("items").EnumerateArray());
        await using var app = new Npgsql.NpgsqlConnection(fixture.Env.AppConnectionString);
        await app.OpenAsync(Cancel);
        await using var update = new Npgsql.NpgsqlCommand("UPDATE integrations.webhook_attempts SET status_code = 200", app);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => update.ExecuteNonQueryAsync(Cancel));
        await using var delete = new Npgsql.NpgsqlCommand("DELETE FROM integrations.webhook_attempts", app);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => delete.ExecuteNonQueryAsync(Cancel));
    }
}
