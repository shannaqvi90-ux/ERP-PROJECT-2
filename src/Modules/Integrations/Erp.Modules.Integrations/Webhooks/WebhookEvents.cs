using System.Text.Json;
using System.Text.Json.Nodes;
using Erp.Kernel.Data;
using Erp.Kernel.Security;
using Erp.Modules.Integrations.Contracts;
using Erp.Modules.Jobs.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Integrations.Webhooks;

/// <summary>Event kinds the integrations module itself publishes.</summary>
public static class WebhookEventKinds
{
    /// <summary>A test event a person sends to a subscription to see that the address answers.</summary>
    public const string Ping = "integrations.webhook.ping";
}

/// <summary>
/// Publishes events of the current workspace: for each active subscription that wants the event, a
/// delivery row and a background job that sends it, both saved with the caller's unit of work. The event
/// holds no business data (the record's type, id and route), so what a receiver can read is decided by the
/// token it reads with.
/// </summary>
internal sealed class WebhookEvents(IntegrationsDbContext db, IJobQueue jobs, ICurrentUser user, IEnumerable<WebhookEventType> types, TimeProvider time) : IWebhookEvents
{
    public async Task PublishAsync(string eventType, Guid recordId, CancellationToken cancellationToken = default)
    {
        var type = types.FirstOrDefault(t => t.Key == eventType) ?? throw new ArgumentException($"'{eventType}' is not a registered webhook event.", nameof(eventType));
        var subscriptions = await db.Subscriptions.AsNoTracking().Where(s => s.IsActive && s.Events.Contains(eventType)).OrderBy(s => s.Id).Select(s => s.Id).ToListAsync(cancellationToken);
        if (subscriptions.Count == 0)
        {
            return;
        }
        await EnqueueAsync(type, Guid.CreateVersion7(), recordId, subscriptions, cancellationToken);
    }

    /// <summary>One delivery of one event to each subscription given.</summary>
    internal async Task<IReadOnlyList<Guid>> EnqueueAsync(WebhookEventType type, Guid eventId, Guid recordId, IReadOnlyList<Guid> subscriptions, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var payload = Payload(type, eventId, recordId, now, user.IsAuthenticated ? user.UserId : null, db);
        var ids = new List<Guid>();
        foreach (var subscription in subscriptions)
        {
            var delivery = new WebhookDelivery
            {
                SubscriptionId = subscription,
                EventId = eventId,
                EventType = type.Key,
                RecordType = type.RecordType,
                RecordId = recordId,
                Payload = payload,
                Status = DeliveryStatus.Pending,
                NextAttemptAt = now,
            };
            db.Deliveries.Add(delivery);
            ids.Add(delivery.Id);
        }
        await db.SaveChangesAsync(cancellationToken);
        foreach (var id in ids)
        {
            await jobs.EnqueueAsync(new JobRequest(WebhookDeliveryJob.TypeKey, new { deliveryId = id }, Source: JobSource.Module), cancellationToken);
        }
        return ids;
    }

    /// <summary>A new delivery of an earlier delivery's event (same event id and body) to the same subscription.</summary>
    internal async Task<Guid> ReplayAsync(WebhookDelivery original, CancellationToken cancellationToken)
    {
        var delivery = new WebhookDelivery
        {
            SubscriptionId = original.SubscriptionId,
            EventId = original.EventId,
            EventType = original.EventType,
            RecordType = original.RecordType,
            RecordId = original.RecordId,
            Payload = original.Payload,
            Status = DeliveryStatus.Pending,
            NextAttemptAt = time.GetUtcNow(),
            ReplayOf = original.Id,
        };
        db.Deliveries.Add(delivery);
        await db.SaveChangesAsync(cancellationToken);
        await jobs.EnqueueAsync(new JobRequest(WebhookDeliveryJob.TypeKey, new { deliveryId = delivery.Id }, Source: JobSource.Module), cancellationToken);
        return delivery.Id;
    }

    private static string Payload(WebhookEventType type, Guid eventId, Guid recordId, DateTimeOffset now, Guid? actor, IntegrationsDbContext db)
    {
        var body = new JsonObject
        {
            ["id"] = eventId,
            ["type"] = type.Key,
            ["occurredAt"] = now.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            ["workspaceId"] = db.CurrentTenantId,
            ["actorId"] = actor,
            ["record"] = new JsonObject
            {
                ["type"] = type.RecordType,
                ["id"] = recordId,
                ["href"] = type.RecordRoute.Replace("{id}", recordId.ToString(), StringComparison.Ordinal),
            },
        };
        return body.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }
}

/// <summary>When a failed delivery is tried again: a growing wait, eight tries in about two days.</summary>
public static class WebhookBackoff
{
    public const int MaxAttempts = 8;

    private static readonly System.Collections.Immutable.ImmutableArray<TimeSpan> Waits =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(6), TimeSpan.FromHours(12), TimeSpan.FromHours(24)];

    /// <summary>The wait after <paramref name="attemptsMade"/> tries (1 to 7); null when no more tries remain.</summary>
    public static TimeSpan? After(int attemptsMade) => attemptsMade >= 1 && attemptsMade <= Waits.Length ? Waits[attemptsMade - 1] : null;
}
