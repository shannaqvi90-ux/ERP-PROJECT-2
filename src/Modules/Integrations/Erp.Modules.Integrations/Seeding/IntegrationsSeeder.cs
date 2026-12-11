using Erp.Kernel.Data;
using Erp.Kernel.Seeding;
using Erp.Modules.Identity.Contracts;
using Erp.Modules.Integrations.Webhooks;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Integrations.Seeding;

/// <summary>
/// Seeds each demo and gate workspace with a few webhook subscriptions and a history of deliveries to them
/// (mostly delivered, some failed or being retried, each with its tries), so the screens have something to
/// show. Tenant B of the gate carries its canary in names and addresses. Nothing is ever sent: the
/// addresses are example domains and the history is already finished. A workspace with subscriptions is left alone.
/// A gate workspace gets the smallest set that still has every kind of row the gates judge (a revoked and an expired
/// token; a webhook for record events and one for test events; deliveries delivered at the first and the second try
/// and one failed after every try): every row of tenant B is sent to every route by the isolation attacks, and each
/// seeded row also brings its audit entries, so the 99 rows of round 1 cost thousands of requests a run.
/// </summary>
internal sealed class IntegrationsSeeder(IntegrationsDbContext db, IUserDirectory users) : ITenantSeeder
{
    public int Order => 140;

    private static readonly System.Collections.Immutable.ImmutableArray<(string Name, string Host, System.Collections.Immutable.ImmutableArray<string> Events)> Subscriptions =
    [
        ("Warehouse system", "warehouse", ["contacts.contact.created", "contacts.contact.updated"]),
        ("Accounting export", "accounts", ["currency.rate.created", "currency.rate.updated", "currency.rate.deleted"]),
        ("Monitoring", "status", ["integrations.webhook.ping"]),
    ];

    /// <summary>A gate workspace's webhooks: one for the record events of exchange rates (created, changed and removed, so the
    /// gates' writes of rates make deliveries of every kind of record event, in each tenant's own log), one for test events.
    /// Not the contact events: the gates write contacts about five times as often as rates, and each delivery brings a job,
    /// tries and audit entries whose ids every id-walking probe sends (about 250 of tenant B's 5,500 ids in round 2's
    /// measurement); one module's events go through the same publishing code as another's, and
    /// <c>WebhookTests.A_workspaces_events_never_reach_another_workspaces_addresses</c> checks contact events between workspaces.</summary>
    private static readonly System.Collections.Immutable.ImmutableArray<(string Name, string Host, System.Collections.Immutable.ImmutableArray<string> Events)> GateSubscriptions =
    [
        ("Accounting export", "accounts", ["currency.rate.created", "currency.rate.updated", "currency.rate.deleted"]),
        ("Monitoring", "status", ["integrations.webhook.ping"]),
    ];

    /// <summary>Deliveries of a gate workspace: with the pattern below, numbers 0 and 5 take two tries, 3 fails after every try.</summary>
    private const int GateDeliveries = 6;

    /// <summary>The history of past integrations: tokens that were revoked or ran out. Their secrets are long gone (no session
    /// belongs to them), so none of them can be used; a workspace makes its own tokens in the screen.</summary>
    private async Task SeedTokensAsync(TenantSeedContext context, CancellationToken cancellationToken)
    {
        var admin = await users.FindByEmailAsync($"admin@{context.Tenant.EmailDomain}", cancellationToken);
        if (admin is null || await db.Tokens.AnyAsync(cancellationToken))
        {
            return;
        }
        var now = DateTimeOffset.UtcNow;
        var past = new[]
        {
            ("Warehouse sync", 90, 30, true, new[] { "contacts.contacts.read", "currency.rates.read" }),
            ("Spreadsheet export", 60, 20, false, new[] { "contacts.contacts.read" }),
            ("Accounting bridge", 400, 12, false, new[] { "currency.rates.read", "currency.rates.create" }),
        };
        foreach (var (name, madeDaysAgo, hintSeed, revoked, permissions) in context.Plan.Profile == SeedProfile.Gate ? past.Where((_, i) => i != 1) : past)
        {
            var made = now.AddDays(-madeDaysAgo);
            db.Tokens.Add(new ApiToken
            {
                Name = context.Mark(name),
                UserId = admin.Id,
                SessionId = Guid.CreateVersion7(),
                Permissions = permissions,
                ExpiresAt = made.AddDays(90),
                RevokedAt = revoked ? made.AddDays(hintSeed) : null,
                TokenHint = (hintSeed * 7919 % 10000).ToString("D4", System.Globalization.CultureInfo.InvariantCulture),
                CreatedAt = made,
            });
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SeedAsync(TenantSeedContext context, CancellationToken cancellationToken)
    {
        if (context.Plan.Profile is not (SeedProfile.Demo or SeedProfile.Gate) || await db.Subscriptions.AnyAsync(cancellationToken))
        {
            return;
        }
        await SeedTokensAsync(context, cancellationToken);
        var made = new List<WebhookSubscription>();
        foreach (var (name, host, events) in context.Plan.Profile == SeedProfile.Gate ? GateSubscriptions : Subscriptions)
        {
            var subscription = new WebhookSubscription
            {
                Name = context.Mark(name),
                Url = $"https://{host}.{context.Tenant.Code}.example/erp-hooks",
                Events = [.. events],
                IsActive = true,
            };
            made.Add(subscription);
            db.Subscriptions.Add(subscription);
        }
        await db.SaveChangesAsync(cancellationToken);

        var count = context.Plan.Profile == SeedProfile.Gate ? GateDeliveries : Math.Clamp(context.Tenant.Volume / 50, 60, 2000);
        var now = DateTimeOffset.UtcNow;
        var anchor = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        for (var i = 0; i < count; i++)
        {
            var subscription = made[i % made.Count];
            var eventType = subscription.Events[i % subscription.Events.Length];
            var recordId = Guid.CreateVersion7();
            var created = anchor.AddMinutes(-(i * 37 % (30 * 24 * 60)));
            // Mostly delivered; one in seven failed after its tries; one in eleven still being retried.
            var failed = i % 7 == 3;
            // A gate workspace has none being retried: the gate replays the first delivery it finds, and a delivery still
            // being tried cannot be replayed (the ids of a batch seeded in one millisecond have no order of their own).
            var retrying = context.Plan.Profile == SeedProfile.Demo && !failed && i % 11 == 5 && created > anchor.AddDays(-2);
            var tries = failed ? WebhookBackoff.MaxAttempts : retrying ? 2 : i % 5 == 0 ? 2 : 1;
            var delivery = new WebhookDelivery
            {
                SubscriptionId = subscription.Id,
                EventId = Guid.CreateVersion7(),
                EventType = eventType,
                RecordType = eventType[..eventType.LastIndexOf('.')],
                RecordId = recordId,
                Payload = System.Text.Json.JsonSerializer.Serialize(new { id = Guid.CreateVersion7(), type = eventType, record = new { type = eventType[..eventType.LastIndexOf('.')], id = recordId } }),
                Status = failed ? DeliveryStatus.Failed : retrying ? DeliveryStatus.Retrying : DeliveryStatus.Delivered,
                Attempts = tries,
                LastStatusCode = failed ? 503 : retrying ? 500 : 200,
                LastError = failed || retrying ? (failed ? "http503" : "http500") : null,
                NextAttemptAt = retrying ? now.AddMinutes(30) : null,
                DeliveredAt = failed || retrying ? null : created.AddSeconds(2),
                CreatedAt = created,
            };
            db.Deliveries.Add(delivery);
            for (var n = 1; n <= tries; n++)
            {
                var last = n == tries;
                var ok = last && !failed && !retrying;
                db.Attempts.Add(new WebhookAttempt
                {
                    DeliveryId = delivery.Id,
                    Number = n,
                    StartedAt = created.AddMinutes(n == 1 ? 0 : n * 5),
                    DurationMs = 40 + (i * 13 + n * 7) % 400,
                    StatusCode = ok ? 200 : failed ? 503 : 500,
                    ResponseExcerpt = ok ? "ok" : "temporarily unavailable",
                });
            }
            if (i % 200 == 199)
            {
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        await db.SaveChangesAsync(cancellationToken);
    }
}
