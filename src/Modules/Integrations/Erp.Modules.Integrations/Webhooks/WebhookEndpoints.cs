using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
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
using Validator = Erp.Kernel.Http.Validator;

namespace Erp.Modules.Integrations.Webhooks;

/// <summary>A row of the webhook subscriptions list.</summary>
public sealed record WebhookRow(Guid Id, string WebhookName, string WebhookUrl, int EventCount, bool IsActive, DateTimeOffset CreatedAt, uint Version, bool CanUpdate);

/// <summary>A webhook subscription as its form shows it. The secret is never in it.</summary>
public sealed record WebhookDto(
    Guid Id,
    string WebhookName,
    string Url,
    [property: Description("The event kinds sent to the address (GET /api/integrations/webhooks/events lists them).")] IReadOnlyList<string> Events,
    bool IsActive,
    [property: Description("Which secret signs the events: it goes up by one each time the secret is rotated.")] int SecretVersion,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    uint Version,
    bool CanUpdate,
    bool CanDelete);

/// <summary>A webhook subscription and its signing secret, in the answer to making it or rotating the secret only.</summary>
public sealed record WebhookSecretDto(
    Guid Id,
    string WebhookName,
    string Url,
    IReadOnlyList<string> Events,
    bool IsActive,
    int SecretVersion,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    uint Version,
    bool CanUpdate,
    bool CanDelete,
    [property: Description("Check a delivery: HMAC-SHA256 of '<X-Erp-Timestamp>.<body>' with this secret, in hex, equals X-Erp-Signature (after 'v1='). Shown now only.")] string Secret)
{
    public static WebhookSecretDto Of(WebhookDto w, string secret) =>
        new(w.Id, w.WebhookName, w.Url, w.Events, w.IsActive, w.SecretVersion, w.CreatedAt, w.UpdatedAt, w.Version, w.CanUpdate, w.CanDelete, secret);
}

/// <summary>Register a webhook address.</summary>
public sealed record CreateWebhookRequest(
    [property: ApiExample("Warehouse system"), StringLength(IntegrationsDbContext.NameLength), RegularExpression(@"^\S(.*\S)?$"), Description("Unique in the workspace; no blank at either end.")] string? WebhookName,
    [property: ApiExample("https://hooks.example.com/erp"), StringLength(IntegrationsDbContext.UrlLength), Description("An https address on the public internet: never a private, loopback or link-local address.")] string? Url,
    [property: ApiItemExample("integrations.webhook.ping"), Description("The event kinds to send, for example [\"contacts.contact.created\"]: at least one, each one the caller may read the records of (GET /api/integrations/webhooks/events lists them).")] IReadOnlyList<string>? Events,
    bool? IsActive);

/// <summary>Change a webhook subscription. The version is the one read.</summary>
public sealed record UpdateWebhookRequest(
    [property: ApiExample("Warehouse system"), StringLength(IntegrationsDbContext.NameLength), RegularExpression(@"^\S(.*\S)?$")] string? WebhookName,
    [property: ApiExample("https://hooks.example.com/erp"), StringLength(IntegrationsDbContext.UrlLength)] string? Url,
    [property: ApiItemExample("integrations.webhook.ping"), Description("The event kinds to send, for example [\"contacts.contact.created\"].")] IReadOnlyList<string>? Events,
    bool? IsActive,
    uint? Version);

/// <summary>A kind of event a subscription can ask for.</summary>
public sealed record WebhookEventDto(
    [property: ApiExample("contacts.contact.created")] string Key,
    string Label,
    [property: Description("The permission needed to subscribe to the event: the one that reads its records; null for a test event.")] string? ReadPermission,
    string RecordType,
    [property: Description("The route that reads one record of the event; {id} is the record's id.")] string RecordRoute,
    bool CanSubscribe);

/// <summary>A test event queued for a subscription.</summary>
public sealed record PingDto(Guid DeliveryId);

internal static class WebhookEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/webhooks", List)
            .WithName("integrations.webhooks.list")
            .WithSummary("The workspace's webhook subscriptions, a page at a time: word search on name and address, filters, sort and paging (the list query contract); by name by default.")
            .RequirePermission(IntegrationsPermissions.WebhooksRead);

        group.MapGet("/webhooks/events", Events)
            .WithName("integrations.webhooks.events")
            .WithSummary("The kinds of event a webhook can ask for, with the permission each needs and the route that reads its record.")
            .RequirePermission(IntegrationsPermissions.WebhooksRead);

        group.MapGet("/webhooks/{id:guid}", Get)
            .WithName("integrations.webhooks.get")
            .WithSummary("One webhook subscription. Never shows the signing secret.")
            .RequirePermission(IntegrationsPermissions.WebhooksRead);

        group.MapPost("/webhooks", Create)
            .WithName("integrations.webhooks.create")
            .WithSummary("Register an https address for the events chosen. The signing secret is in this answer only (rotate it to get a new one). Addresses that reach private, loopback or link-local networks are refused.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequirePermission(IntegrationsPermissions.WebhooksCreate);

        group.MapPut("/webhooks/{id:guid}", Update)
            .WithName("integrations.webhooks.update")
            .WithSummary("Change a subscription's name, address or events, or switch it on or off. A switched-off subscription gets no events.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(IntegrationsPermissions.WebhooksUpdate);

        group.MapDelete("/webhooks/{id:guid}", Delete)
            .WithName("integrations.webhooks.delete")
            .WithSummary("Remove a subscription and its delivery log.")
            .RequirePermission(IntegrationsPermissions.WebhooksDelete);

        group.MapPost("/webhooks/{id:guid}/rotate-secret", Rotate)
            .WithName("integrations.webhooks.rotateSecret")
            .WithSummary("Make a new signing secret for the subscription: the old one stops signing at once, and deliveries not yet sent are signed with the new one. The new secret is in this answer only.")
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequirePermission(IntegrationsPermissions.WebhooksUpdate);

        group.MapPost("/webhooks/{id:guid}/ping", Ping)
            .WithName("integrations.webhooks.ping")
            .WithSummary("Send a test event (integrations.webhook.ping) to the subscription's address: the answer names the delivery to follow in the delivery log.")
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(IntegrationsPermissions.WebhooksUpdate);
    }

    private static async Task<Results<Ok<ListPage<WebhookRow>>, ProblemHttpResult>> List(
        IntegrationsDbContext db, ModuleCatalog catalog, [AsParameters] ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await PageAsync(db, catalog, request, http, cancellationToken);
        return result.Problem is { } problem ? problem : TypedResults.Ok(result.ToPage(r => r));
    }

    internal static async Task<ListResult<WebhookRow>> PageAsync(IntegrationsDbContext db, ModuleCatalog catalog, ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await catalog.ListBinding<WebhookSubscription>(IntegrationsLists.Webhooks).QueryAsync(db.Subscriptions.AsNoTracking(), request, http, cancellationToken);
        if (result.Problem is not null)
        {
            return result.Map(_ => (WebhookRow)null!);
        }
        var canUpdate = http.RequestServices.GetRequiredService<ICurrentUser>().Has(IntegrationsPermissions.WebhooksUpdate);
        return result.Map(s => new WebhookRow(s.Id, s.Name, s.Url, s.Events.Length, s.IsActive, s.CreatedAt, s.Version, canUpdate));
    }

    private static WebhookDto ToDto(WebhookSubscription s, ICurrentUser user) =>
        new(s.Id, s.Name, s.Url, s.Events.Order(StringComparer.Ordinal).ToList(), s.IsActive, s.SecretVersion, s.CreatedAt, s.UpdatedAt, s.Version,
            user.Has(IntegrationsPermissions.WebhooksUpdate), user.Has(IntegrationsPermissions.WebhooksDelete));

    private static async Task<Results<Ok<WebhookDto>, ProblemHttpResult>> Get(Guid id, IntegrationsDbContext db, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var subscription = await db.Subscriptions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        return subscription is null ? Problems.NotFound(http) : TypedResults.Ok(ToDto(subscription, user));
    }

    private static Ok<List<WebhookEventDto>> Events(IEnumerable<WebhookEventType> types, StringCatalog strings, ICurrentUser user, HttpContext http)
    {
        var language = Languages.ForRequest(http);
        return TypedResults.Ok(types.OrderBy(t => t.Key, StringComparer.Ordinal)
            .Select(t => new WebhookEventDto(t.Key, strings.Get(t.LabelKey, language), t.ReadPermission, t.RecordType, t.RecordRoute, t.ReadPermission is null || user.Has(t.ReadPermission)))
            .ToList());
    }

    /// <summary>The problems with a name, address and event list (and the refusal when an event is not the caller's to ask for).</summary>
    private static async Task<(Validator Validator, Uri? Uri, List<string>? Events, ProblemHttpResult? Refused)> CheckAsync(
        string? name, string? url, IReadOnlyList<string>? events, HttpContext http, IEnumerable<WebhookEventType> types, ICurrentUser user, AddressPolicy policy, CancellationToken cancellationToken)
    {
        var validator = new Validator(http).Required("webhookName", name).MaxLength("webhookName", name, IntegrationsDbContext.NameLength).Required("url", url);
        Uri? uri = null;
        if (!string.IsNullOrWhiteSpace(url))
        {
            var refusal = policy.Refusal(url, out uri);
            if (refusal is null && uri is not null)
            {
                refusal = await policy.RefusalResolvedAsync(uri, cancellationToken);
            }
            validator.Must(refusal is null, "url", refusal ?? "integrationsUrlInvalid");
        }
        var chosen = events?.Distinct(StringComparer.Ordinal).ToList();
        validator.Must(chosen is { Count: > 0 }, "events", "integrationsWebhookEventsNeeded");
        ProblemHttpResult? refused = null;
        if (chosen is not null)
        {
            var known = types.ToDictionary(t => t.Key, StringComparer.Ordinal);
            validator.Must(chosen.All(known.ContainsKey), "events", "unknownIds");
            if (validator.IsValid && chosen.Any(e => known[e].ReadPermission is { } needed && !user.Has(needed)))
            {
                // The event tells that a record of that kind changed: only someone who may read them may ask for it.
                refused = Problems.Forbidden(http, "integrations.eventNotAllowed");
            }
        }
        return (validator, uri, chosen, refused);
    }

    private static async Task<Results<Created<WebhookSecretDto>, ProblemHttpResult>> Create(
        CreateWebhookRequest request, IntegrationsDbContext db, IEnumerable<WebhookEventType> types, ICurrentUser user, AddressPolicy policy, WebhookSigning signing,
        HttpContext http, CancellationToken cancellationToken)
    {
        if (!signing.Configured)
        {
            return Problems.Result(http, StatusCodes.Status503ServiceUnavailable, "integrations.signingKeyMissing");
        }
        var name = request.WebhookName?.Trim();
        var (validator, uri, events, refused) = await CheckAsync(name, request.Url, request.Events, http, types, user, policy, cancellationToken);
        if (validator.IsValid && refused is not null)
        {
            return refused;
        }
        if (validator.IsValid && await db.Subscriptions.AnyAsync(s => s.Name == name, cancellationToken))
        {
            validator.Add("webhookName", "integrationsWebhookNameTaken");
        }
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        var subscription = new WebhookSubscription { Name = name!, Url = uri!.AbsoluteUri, Events = events!.Order(StringComparer.Ordinal).ToArray(), IsActive = request.IsActive ?? true };
        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync(cancellationToken);
        var secret = signing.Secret(subscription.TenantId, subscription.Id, subscription.SecretVersion);
        return TypedResults.Created($"/api/integrations/webhooks/{subscription.Id}", WebhookSecretDto.Of(ToDto(subscription, user), secret));
    }

    private static async Task<Results<Ok<WebhookDto>, ProblemHttpResult>> Update(
        Guid id, UpdateWebhookRequest request, IntegrationsDbContext db, IEnumerable<WebhookEventType> types, ICurrentUser user, AddressPolicy policy,
        HttpContext http, CancellationToken cancellationToken)
    {
        var name = request.WebhookName?.Trim();
        var (validator, uri, events, refused) = await CheckAsync(name, request.Url, request.Events, http, types, user, policy, cancellationToken);
        validator.Required("isActive", request.IsActive).Required("version", request.Version);
        if (validator.IsValid && refused is not null)
        {
            return refused;
        }
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        var subscription = await db.Subscriptions.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (subscription is null)
        {
            return Problems.NotFound(http);
        }
        if (name != subscription.Name && await db.Subscriptions.AnyAsync(s => s.Name == name && s.Id != id, cancellationToken))
        {
            return validator.Add("webhookName", "integrationsWebhookNameTaken").ToResult();
        }
        db.Entry(subscription).Property(s => s.Version).OriginalValue = request.Version!.Value;
        subscription.Name = name!;
        subscription.Url = uri!.AbsoluteUri;
        subscription.Events = events!.Order(StringComparer.Ordinal).ToArray();
        subscription.IsActive = request.IsActive!.Value;
        db.Entry(subscription).Property(s => s.UpdatedAt).IsModified = true;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToDto(subscription, user));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> Delete(Guid id, IntegrationsDbContext db, HttpContext http, CancellationToken cancellationToken)
    {
        var subscription = await db.Subscriptions.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (subscription is null)
        {
            return Problems.NotFound(http);
        }
        db.Subscriptions.Remove(subscription);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<WebhookSecretDto>, ProblemHttpResult>> Rotate(
        Guid id, IntegrationsDbContext db, ICurrentUser user, WebhookSigning signing, HttpContext http, CancellationToken cancellationToken)
    {
        if (!signing.Configured)
        {
            return Problems.Result(http, StatusCodes.Status503ServiceUnavailable, "integrations.signingKeyMissing");
        }
        var subscription = await db.Subscriptions.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (subscription is null)
        {
            return Problems.NotFound(http);
        }
        subscription.SecretVersion++;
        db.Entry(subscription).Property(s => s.UpdatedAt).IsModified = true;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(WebhookSecretDto.Of(ToDto(subscription, user), signing.Secret(subscription.TenantId, subscription.Id, subscription.SecretVersion)));
    }

    private static async Task<Results<Ok<PingDto>, ProblemHttpResult>> Ping(
        Guid id, IntegrationsDbContext db, WebhookEvents events, IEnumerable<WebhookEventType> types, HttpContext http, CancellationToken cancellationToken)
    {
        var subscription = await db.Subscriptions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (subscription is null)
        {
            return Problems.NotFound(http);
        }
        if (!subscription.IsActive)
        {
            return Problems.Conflict(http, "integrations.subscriptionOff");
        }
        var type = types.Single(t => t.Key == WebhookEventKinds.Ping);
        var created = await events.EnqueueAsync(type, Guid.CreateVersion7(), subscription.Id, [subscription.Id], cancellationToken);
        return TypedResults.Ok(new PingDto(created[0]));
    }
}
