using Erp.Kernel.Lists;
using Erp.Modules.Integrations.Contracts;

namespace Erp.Modules.Integrations.Webhooks;

/// <summary>The webhook subscriptions list over <c>integrations.webhook_subscriptions</c>: by name; search on name and address
/// (trigram index); filter by name, address, whether it is on, and when it was added.</summary>
internal static class WebhooksList
{
    public static ListBinding<WebhookSubscription> Create() =>
        ListBinding<WebhookSubscription>.For(new ListDefinition(
                IntegrationsLists.Webhooks, "integrations.webhooks.title", IntegrationsPermissions.WebhooksRead, "/api/integrations/webhooks",
                [
                    new ListColumn("webhookName", "integrations.webhook.name", ListColumnType.Text, Sortable: true, Filterable: true, Width: ListColumnWidth.Wide),
                    new ListColumn("webhookUrl", "integrations.webhook.url", ListColumnType.Text, Sortable: true, Filterable: true, Width: ListColumnWidth.Wide),
                    new ListColumn("isActive", "integrations.webhook.active", ListColumnType.Boolean, Sortable: true, Filterable: true, Groupable: true,
                        TrueLabelKey: "integrations.webhook.on", FalseLabelKey: "integrations.webhook.off", Width: ListColumnWidth.Narrow),
                    new ListColumn("createdAt", "integrations.webhook.createdAt", ListColumnType.DateTime, Sortable: true, Filterable: true),
                ],
                SearchFields: ["webhookName", "webhookUrl"],
                DefaultSort: "webhookName",
                Presets:
                [
                    new ListPreset("on", "integrations.webhooks.view.on", Filter: "isActive eq true"),
                    new ListPreset("off", "integrations.webhooks.view.off", Filter: "isActive eq false"),
                ]),
                r => r.Id)
            .Column("webhookName", r => r.Name)
            .Column("webhookUrl", r => r.Url)
            .Column("isActive", r => r.IsActive)
            .Column("createdAt", r => r.CreatedAt);
}

/// <summary>The delivery log over <c>integrations.webhook_delivery_log</c>: newest first; search on the event and the kind of
/// record (trigram index); filter by subscription, event, state, tries, answer code and the moments; group by state or event.</summary>
internal static class DeliveriesList
{
    public static readonly IReadOnlyList<ListChoice> Statuses =
    [
        new(DeliveryStatus.Pending, "integrations.delivery.status.pending"),
        new(DeliveryStatus.Retrying, "integrations.delivery.status.retrying"),
        new(DeliveryStatus.Delivered, "integrations.delivery.status.delivered"),
        new(DeliveryStatus.Failed, "integrations.delivery.status.failed"),
    ];

    public static ListBinding<WebhookDelivery> Create() =>
        ListBinding<WebhookDelivery>.For(new ListDefinition(
                IntegrationsLists.Deliveries, "integrations.deliveries.title", IntegrationsPermissions.DeliveriesRead, "/api/integrations/deliveries",
                [
                    new ListColumn("eventType", "integrations.delivery.event", ListColumnType.Text, Sortable: true, Filterable: true, Groupable: true, Width: ListColumnWidth.Wide),
                    new ListColumn("subscriptionId", "integrations.delivery.subscription", ListColumnType.Reference, Filterable: true, LabelField: "subscriptionName"),
                    new ListColumn("deliveryStatus", "integrations.delivery.status", ListColumnType.Choice, Sortable: true, Filterable: true, Groupable: true, Choices: Statuses, Width: ListColumnWidth.Narrow),
                    new ListColumn("tryCount", "integrations.delivery.tries", ListColumnType.Number, Sortable: true, Filterable: true, Width: ListColumnWidth.Narrow),
                    new ListColumn("responseCode", "integrations.delivery.responseCode", ListColumnType.Number, Sortable: true, Filterable: true, Width: ListColumnWidth.Narrow),
                    new ListColumn("deliveredAt", "integrations.delivery.deliveredAt", ListColumnType.DateTime, Sortable: true, Filterable: true),
                    new ListColumn("recordType", "integrations.delivery.recordType", ListColumnType.Text, Filterable: true, Hidden: true),
                    // Last, never beside a date (see the jobs list): a number and a date printed back to back read as one number.
                    new ListColumn("createdAt", "integrations.delivery.createdAt", ListColumnType.DateTime, Sortable: true, Filterable: true),
                ],
                SearchFields: ["eventType", "recordType"],
                DefaultSort: "-createdAt",
                Presets:
                [
                    new ListPreset("failed", "integrations.deliveries.view.failed", Filter: "deliveryStatus eq 'failed'"),
                    new ListPreset("retrying", "integrations.deliveries.view.retrying", Filter: "deliveryStatus eq 'retrying'"),
                    new ListPreset("byStatus", "integrations.deliveries.view.byStatus", GroupBy: "deliveryStatus"),
                    new ListPreset("byEvent", "integrations.deliveries.view.byEvent", GroupBy: "eventType"),
                ]),
                r => r.Id)
            .Column("eventType", r => r.EventType)
            .Column("subscriptionId", r => r.SubscriptionId)
            .Column("deliveryStatus", r => r.Status)
            .Column("tryCount", r => r.Attempts)
            .Column("responseCode", r => r.LastStatusCode)
            .Column("deliveredAt", r => r.DeliveredAt)
            .Column("recordType", r => r.RecordType)
            .Column("createdAt", r => r.CreatedAt);
}
