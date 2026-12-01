using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Integrations.Contracts;

/// <summary>Permissions of the integrations module: API tokens and webhooks.</summary>
public static class IntegrationsPermissions
{
    /// <summary>See the workspace's API tokens (never the token itself).</summary>
    public const string TokensRead = "integrations.tokens.read";

    /// <summary>Make an API token with some of the caller's own permissions.</summary>
    public const string TokensCreate = "integrations.tokens.create";

    /// <summary>Revoke an API token: it stops working at once.</summary>
    public const string TokensRevoke = "integrations.tokens.revoke";

    /// <summary>See the workspace's webhook subscriptions.</summary>
    public const string WebhooksRead = "integrations.webhooks.read";

    /// <summary>Register a webhook address.</summary>
    public const string WebhooksCreate = "integrations.webhooks.create";

    /// <summary>Change a webhook subscription: address, events, on or off; rotate its signing secret; send a test event.</summary>
    public const string WebhooksUpdate = "integrations.webhooks.update";

    /// <summary>Remove a webhook subscription (its delivery log goes with it).</summary>
    public const string WebhooksDelete = "integrations.webhooks.delete";

    /// <summary>See the log of webhook deliveries with every attempt and the answer received.</summary>
    public const string DeliveriesRead = "integrations.deliveries.read";

    /// <summary>Send a delivery again.</summary>
    public const string DeliveriesReplay = "integrations.deliveries.replay";

    public static readonly IReadOnlyList<string> All =
    [
        TokensRead, TokensCreate, TokensRevoke, WebhooksRead, WebhooksCreate, WebhooksUpdate, WebhooksDelete, DeliveriesRead, DeliveriesReplay,
    ];
}

/// <summary>Keys of the integrations module's registered lists.</summary>
public static class IntegrationsLists
{
    public const string Tokens = "integrations.tokens";
    public const string Webhooks = "integrations.webhooks";
    public const string Deliveries = "integrations.deliveries";
}

/// <summary>
/// A kind of event a module publishes for webhooks: a record created, changed, approved. A tenant
/// subscribes an address to the kinds it wants. The event carries no business data, only which record
/// and what happened (and the route to read it): the receiver reads the record through the API with
/// its own token, so what it sees is decided by that token's permissions and never by the event.
/// </summary>
/// <param name="Key"><c>module.record.what</c> in lower camel case (for example <c>contacts.contact.created</c>).</param>
/// <param name="LabelKey">Server string key of the event's name, in English and Arabic.</param>
/// <param name="ReadPermission">The permission that lets a person read the record: a subscription may name
/// the event only when its maker holds it (the event tells that such a record changed). Null for an event that
/// tells nothing about a record (a test event).</param>
/// <param name="RecordType">Kind of record, for example <c>contacts.contact</c>.</param>
/// <param name="RecordRoute">The route that reads one record, <c>{id}</c> standing for its id.</param>
public sealed record WebhookEventType(string Key, string LabelKey, string? ReadPermission, string RecordType, string RecordRoute)
{
    private static readonly Regex KeyRegex = new("^[a-z][a-zA-Z0-9]*\\.[a-z][a-zA-Z0-9]*\\.[a-z][a-zA-Z0-9]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsKey(string? key) => key is not null && key.Length <= 80 && KeyRegex.IsMatch(key);

    public IEnumerable<string> Problems()
    {
        if (!IsKey(Key))
        {
            yield return $"webhook event '{Key}': the key must look like 'module.record.what' (lower camel case, at most 80 characters)";
        }
        if (string.IsNullOrWhiteSpace(LabelKey) || ReadPermission is { Length: 0 } || string.IsNullOrWhiteSpace(RecordType) || !RecordRoute.Contains("{id}", StringComparison.Ordinal))
        {
            yield return $"webhook event '{Key}': needs a label key, a record type (and a read permission or none) and a record route with {{id}}";
        }
    }
}

/// <summary>Publishes webhook events of the current workspace. Saved with the caller's unit of work:
/// nothing is sent for a rolled-back request, and the delivery is queued as a background job.</summary>
public interface IWebhookEvents
{
    /// <summary>The record <paramref name="recordId"/> had <paramref name="eventType"/> happen to it. Every active
    /// subscription of the workspace that wants the event gets a delivery.</summary>
    /// <exception cref="ArgumentException">The event kind is not registered.</exception>
    Task PublishAsync(string eventType, Guid recordId, CancellationToken cancellationToken = default);
}

/// <summary>How a module registers the events it publishes.</summary>
public static class WebhookRegistration
{
    public static IServiceCollection AddWebhookEvent(this IServiceCollection services, WebhookEventType type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var problems = type.Problems().ToList();
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(string.Join("\n", problems));
        }
        services.AddSingleton(type);
        return services;
    }
}

public static class WebhookPublishing
{
    /// <summary>Publish an event when the host has the integrations module (a host without it publishes nothing).</summary>
    public static Task PublishWebhookAsync(this IServiceProvider services, string eventType, Guid recordId, CancellationToken cancellationToken = default) =>
        services.GetService<IWebhookEvents>() is { } events ? events.PublishAsync(eventType, recordId, cancellationToken) : Task.CompletedTask;
}
