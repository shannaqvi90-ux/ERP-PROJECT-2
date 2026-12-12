using System.ComponentModel;
using Erp.Kernel.Hosting;
using Erp.Kernel.Http;
using Erp.Kernel.Lists;
using Erp.Kernel.Localization;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Modules.Integrations.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Integrations.Webhooks;

/// <summary>A row of the delivery log.</summary>
public sealed record DeliveryRow(
    Guid Id,
    string EventType,
    string EventLabel,
    Guid SubscriptionId,
    string? SubscriptionName,
    string DeliveryStatus,
    int TryCount,
    int? ResponseCode,
    DateTimeOffset? DeliveredAt,
    string RecordType,
    DateTimeOffset CreatedAt,
    Guid? ReplayOf,
    bool CanReplay);

/// <summary>One try of a delivery.</summary>
public sealed record AttemptDto(
    int Number,
    DateTimeOffset StartedAt,
    int DurationMs,
    [property: Description("The answer's HTTP status; null when no answer came.")] int? StatusCode,
    [property: Description("When no answer came or it was a redirect: timeout, connection, tls, unresolved, blockedAddress, redirect, signingKeyMissing.")] string? Error,
    [property: Description("The first part of the answer's body, as received.")] string ResponseExcerpt);

/// <summary>A delivery with its payload and every try.</summary>
public sealed record DeliveryDto(
    Guid Id,
    Guid EventId,
    string EventType,
    string EventLabel,
    Guid SubscriptionId,
    string? SubscriptionName,
    string DeliveryStatus,
    int TryCount,
    int? ResponseCode,
    string? LastError,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? DeliveredAt,
    string RecordType,
    Guid RecordId,
    [property: Description("The JSON body sent to the address.")] System.Text.Json.JsonElement Payload,
    IReadOnlyList<AttemptDto> Attempts,
    DateTimeOffset CreatedAt,
    Guid? ReplayOf,
    bool CanReplay);

/// <summary>The delivery a replay made.</summary>
public sealed record ReplayDto(Guid DeliveryId);

internal static class DeliveryEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/deliveries", List)
            .WithName("integrations.deliveries.list")
            .WithSummary("The log of webhook deliveries, a page at a time: word search on event and record kind, filters (subscription, event, state, tries, answer code, moments), sort, paging and grouping; newest first.")
            .RequirePermission(IntegrationsPermissions.DeliveriesRead);

        group.MapGet("/deliveries/{id:guid}", Get)
            .WithName("integrations.deliveries.get")
            .WithSummary("One delivery with the JSON sent and every try: when, how long, the status and the first part of the answer.")
            .RequirePermission(IntegrationsPermissions.DeliveriesRead);

        group.MapPost("/deliveries/{id:guid}/replay", Replay)
            .WithName("integrations.deliveries.replay")
            .WithSummary("Send a delivery again: a new delivery of the same event (same event id, so the receiver can tell) to the same subscription, which must be on. A delivery still being tried cannot be replayed.")
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(IntegrationsPermissions.DeliveriesReplay);
    }

    private static async Task<Results<Ok<ListPage<DeliveryRow>>, ProblemHttpResult>> List(
        IntegrationsDbContext db, ModuleCatalog catalog, [AsParameters] ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await PageAsync(db, catalog, request, http, cancellationToken);
        return result.Problem is { } problem ? problem : TypedResults.Ok(result.ToPage(r => r));
    }

    internal static async Task<ListResult<DeliveryRow>> PageAsync(IntegrationsDbContext db, ModuleCatalog catalog, ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await catalog.ListBinding<WebhookDelivery>(IntegrationsLists.Deliveries).QueryAsync(db.Deliveries.AsNoTracking(), request, http, cancellationToken);
        if (result.Problem is not null)
        {
            return result.Map(_ => (DeliveryRow)null!);
        }
        var services = http.RequestServices;
        var ids = result.Rows.Select(d => d.SubscriptionId).Distinct().ToList();
        var names = ids.Count == 0 ? [] : await db.Subscriptions.AsNoTracking().Where(s => ids.Contains(s.Id)).Select(s => new { s.Id, s.Name }).ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var labels = Labels(services, http);
        var canReplay = services.GetRequiredService<ICurrentUser>().Has(IntegrationsPermissions.DeliveriesReplay);
        return result.Map(d => new DeliveryRow(d.Id, d.EventType, labels(d.EventType), d.SubscriptionId, names.GetValueOrDefault(d.SubscriptionId), d.Status, d.Attempts, d.LastStatusCode,
            d.DeliveredAt, d.RecordType, d.CreatedAt, d.ReplayOf, canReplay && d.Status is DeliveryStatus.Delivered or DeliveryStatus.Failed));
    }

    private static Func<string, string> Labels(IServiceProvider services, HttpContext http)
    {
        var strings = services.GetRequiredService<StringCatalog>();
        var language = Languages.ForRequest(http);
        var types = services.GetServices<WebhookEventType>().ToDictionary(t => t.Key, StringComparer.Ordinal);
        return key => types.TryGetValue(key, out var type) ? strings.Get(type.LabelKey, language) : key;
    }

    private static async Task<Results<Ok<DeliveryDto>, ProblemHttpResult>> Get(Guid id, IntegrationsDbContext db, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var d = await db.Deliveries.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (d is null)
        {
            return Problems.NotFound(http);
        }
        var attempts = await db.Attempts.AsNoTracking().Where(a => a.DeliveryId == id).OrderBy(a => a.Number)
            .Select(a => new AttemptDto(a.Number, a.StartedAt, a.DurationMs, a.StatusCode, a.Error, a.ResponseExcerpt)).ToListAsync(cancellationToken);
        var name = await db.Subscriptions.AsNoTracking().Where(s => s.Id == d.SubscriptionId).Select(s => s.Name).SingleOrDefaultAsync(cancellationToken);
        return TypedResults.Ok(new DeliveryDto(d.Id, d.EventId, d.EventType, Labels(http.RequestServices, http)(d.EventType), d.SubscriptionId, name, d.Status, d.Attempts, d.LastStatusCode,
            d.LastError, d.NextAttemptAt, d.DeliveredAt, d.RecordType, d.RecordId, System.Text.Json.JsonDocument.Parse(d.Payload).RootElement.Clone(), attempts, d.CreatedAt, d.ReplayOf,
            user.Has(IntegrationsPermissions.DeliveriesReplay) && d.Status is DeliveryStatus.Delivered or DeliveryStatus.Failed));
    }

    private static async Task<Results<Ok<ReplayDto>, ProblemHttpResult>> Replay(
        Guid id, IntegrationsDbContext db, WebhookEvents events, IEnumerable<WebhookEventType> types, HttpContext http, CancellationToken cancellationToken)
    {
        var original = await db.Deliveries.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (original is null)
        {
            return Problems.NotFound(http);
        }
        if (original.Status is DeliveryStatus.Pending or DeliveryStatus.Retrying)
        {
            return Problems.Conflict(http, "integrations.deliveryInFlight");
        }
        var subscription = await db.Subscriptions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == original.SubscriptionId, cancellationToken);
        if (subscription is not { IsActive: true })
        {
            return Problems.Conflict(http, "integrations.subscriptionOff");
        }
        var type = types.FirstOrDefault(t => t.Key == original.EventType);
        if (type is null)
        {
            // The kind is gone from this build: nothing can name its record or label it.
            return Problems.Conflict(http, "integrations.eventGone");
        }
        var replay = await events.ReplayAsync(original, cancellationToken);
        return TypedResults.Ok(new ReplayDto(replay));
    }
}
