using System.Text;
using Erp.Modules.Jobs.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Integrations.Webhooks;

/// <summary>
/// Sends one delivery: signs the event with its subscription's secret, posts it to the subscription's address
/// (checked again as the connection is made), records the try with the answer received, and either finishes
/// the delivery or queues the next try with the back-off wait. A try's record is kept whatever its outcome,
/// so the retry is the job's own new run, not a failure of this one (a failed job run would undo what it
/// wrote). Runs as system work inside the workspace's row-level security.
/// </summary>
internal sealed class WebhookDeliveryJob(WebhookSigning signing, WebhookSender sender, AddressPolicy policy, TimeProvider time) : IJobHandler
{
    public const string TypeKey = "integrations.deliverWebhook";

    public static readonly JobType Type = new(TypeKey, "job.type.integrations.deliverWebhook", MaxAttempts: 3, Timeout: TimeSpan.FromMinutes(2),
        Description: "job.type.integrations.deliverWebhook.description");

    public async Task RunAsync(IJobContext context)
    {
        if (context.Payload.ValueKind != System.Text.Json.JsonValueKind.Object || !context.Payload.TryGetProperty("deliveryId", out var idValue) || !idValue.TryGetGuid(out var deliveryId))
        {
            throw new JobFailure("integrations.deliverWebhook.payload", new JobText("The job names no delivery.", "لا تحدد المهمة عملية تسليم."), retry: false);
        }
        var db = context.Services.GetRequiredService<IntegrationsDbContext>();
        var delivery = await db.Deliveries.SingleOrDefaultAsync(d => d.Id == deliveryId, context.Cancellation);
        if (delivery is null || delivery.Status is DeliveryStatus.Delivered or DeliveryStatus.Failed)
        {
            return;
        }
        var subscription = await db.Subscriptions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == delivery.SubscriptionId, context.Cancellation);
        var now = time.GetUtcNow();
        if (subscription is null || !subscription.IsActive)
        {
            Finish(delivery, DeliveryStatus.Failed, "subscriptionOff", null, null);
            await db.SaveChangesAsync(context.Cancellation);
            return;
        }

        SendResult result;
        if (!signing.Configured)
        {
            result = new SendResult(null, "signingKeyMissing", "", 0);
        }
        else if (policy.Refusal(subscription.Url, out var uri) is { } refusal)
        {
            // The address was registered before a rule tightened, or was edited around it: nothing is sent.
            result = new SendResult(null, "blockedAddress", refusal, 0);
        }
        else
        {
            var secret = signing.Secret(subscription.TenantId, subscription.Id, subscription.SecretVersion);
            var body = Encoding.UTF8.GetBytes(delivery.Payload);
            var timestamp = now.ToUnixTimeSeconds();
            result = await sender.SendAsync(uri!, delivery.EventType, delivery.Id, timestamp, WebhookSigning.Sign(secret, timestamp, body), body, context.Cancellation);
        }

        var number = delivery.Attempts + 1;
        db.Attempts.Add(new WebhookAttempt
        {
            DeliveryId = delivery.Id,
            Number = number,
            StartedAt = now,
            DurationMs = result.DurationMs,
            StatusCode = result.StatusCode,
            Error = result.Error,
            ResponseExcerpt = result.Excerpt,
        });
        delivery.Attempts = number;
        delivery.LastStatusCode = result.StatusCode;
        if (result.Delivered)
        {
            Finish(delivery, DeliveryStatus.Delivered, null, result.StatusCode, now);
        }
        else if (result.Permanent || WebhookBackoff.After(number) is null)
        {
            Finish(delivery, DeliveryStatus.Failed, result.Error ?? $"http{result.StatusCode}", result.StatusCode, null);
        }
        else
        {
            var next = now + WebhookBackoff.After(number)!.Value;
            delivery.Status = DeliveryStatus.Retrying;
            delivery.LastError = result.Error ?? $"http{result.StatusCode}";
            delivery.NextAttemptAt = next;
            await db.SaveChangesAsync(context.Cancellation);
            await context.Services.GetRequiredService<IJobQueue>().EnqueueAsync(
                new JobRequest(TypeKey, new { deliveryId = delivery.Id }, RunAt: next, Source: JobSource.Module), context.Cancellation);
            context.SetResult(new { attempt = number, status = delivery.Status, nextAttemptAt = next });
            return;
        }
        await db.SaveChangesAsync(context.Cancellation);
        context.SetResult(new { attempt = number, status = delivery.Status, statusCode = result.StatusCode });
    }

    private static void Finish(WebhookDelivery delivery, string status, string? error, int? statusCode, DateTimeOffset? deliveredAt)
    {
        delivery.Status = status;
        delivery.LastError = error;
        delivery.LastStatusCode = statusCode ?? delivery.LastStatusCode;
        delivery.NextAttemptAt = null;
        delivery.DeliveredAt = deliveredAt;
    }
}
