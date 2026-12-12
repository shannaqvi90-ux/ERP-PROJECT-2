using Erp.Kernel.Lists;
using Erp.Modules.Notifications.Contracts;

namespace Erp.Modules.Notifications.Inbox;

/// <summary>The local mail catcher's list over <c>notifications.mails</c>: newest first; search on subject and address.</summary>
internal static class MailList
{
    public const string Key = "notifications.mail";

    public static readonly IReadOnlyList<ListChoice> Statuses =
    [
        new(MailStatus.Caught, "notifications.mail.status.caught"),
        new(MailStatus.Sent, "notifications.mail.status.sent"),
        new(MailStatus.Failed, "notifications.mail.status.failed"),
    ];

    public static ListBinding<Mail> Create() =>
        ListBinding<Mail>.For(new ListDefinition(
                Key, "notifications.mail.title", NotificationsPermissions.MailInspect, "/api/notifications/mail",
                [
                    new ListColumn("mailSubject", "notifications.mail.subject", ListColumnType.Text, Sortable: true, Filterable: true, Width: ListColumnWidth.Wide),
                    new ListColumn("mailTo", "notifications.mail.to", ListColumnType.Text, Sortable: true, Filterable: true, Width: ListColumnWidth.Wide),
                    new ListColumn("deliveryState", "notifications.mail.status", ListColumnType.Choice, Sortable: true, Filterable: true, Groupable: true, Choices: Statuses, Width: ListColumnWidth.Narrow),
                    new ListColumn("mailKind", "notifications.column.kind", ListColumnType.Text, Sortable: true, Filterable: true, Groupable: true, Hidden: true),
                    new ListColumn("sentAt", "notifications.mail.sentAt", ListColumnType.DateTime, Sortable: true, Filterable: true),
                ],
                SearchFields: ["mailSubject", "mailTo"],
                DefaultSort: "-sentAt",
                Presets:
                [
                    new ListPreset("failed", "notifications.mail.view.failed", Filter: "deliveryState eq 'failed'"),
                    new ListPreset("byKind", "notifications.view.byKind", GroupBy: "mailKind"),
                ]),
                r => r.Id)
            .Column("mailSubject", r => r.Subject)
            .Column("mailTo", r => r.ToAddress)
            .Column("deliveryState", r => r.Status)
            .Column("mailKind", r => r.Kind)
            .Column("sentAt", r => r.CreatedAt);
}
