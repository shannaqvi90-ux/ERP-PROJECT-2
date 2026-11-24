using Erp.Kernel.Lists;
using Erp.Modules.Notifications.Contracts;

namespace Erp.Modules.Notifications.Inbox;

/// <summary>
/// The caller's own notifications over <c>notifications.notifications</c> (the endpoint narrows the rows to the
/// caller's before the list contract runs): newest first; search on the text in both languages; filter by kind,
/// whether it was read and when it came.
/// </summary>
internal static class NotificationsList
{
    public const string Key = "notifications.inbox";

    public static ListBinding<Notification> Create() =>
        ListBinding<Notification>.For(new ListDefinition(
                Key, "notifications.inbox.title", NotificationsPermissions.InboxRead, "/api/notifications/inbox",
                [
                    new ListColumn("titleEn", "notifications.column.title", ListColumnType.Text, Sortable: true, Filterable: true, ArabicField: "titleAr", Width: ListColumnWidth.Wide),
                    new ListColumn("titleAr", "notifications.column.titleAr", ListColumnType.Text, Filterable: true, Hidden: true),
                    new ListColumn("bodyEn", "notifications.column.body", ListColumnType.Text, Filterable: true, ArabicField: "bodyAr", Width: ListColumnWidth.Wide),
                    new ListColumn("bodyAr", "notifications.column.bodyAr", ListColumnType.Text, Filterable: true, Hidden: true),
                    new ListColumn("notificationKind", "notifications.column.kind", ListColumnType.Text, Sortable: true, Filterable: true, Groupable: true, Hidden: true),
                    new ListColumn("isRead", "notifications.column.read", ListColumnType.Boolean, Sortable: true, Filterable: true, Groupable: true,
                        TrueLabelKey: "notifications.read", FalseLabelKey: "notifications.unread", Width: ListColumnWidth.Narrow),
                    new ListColumn("createdAt", "notifications.column.createdAt", ListColumnType.DateTime, Sortable: true, Filterable: true),
                ],
                SearchFields: ["titleEn", "titleAr", "bodyEn", "bodyAr"],
                DefaultSort: "-createdAt",
                Presets:
                [
                    new ListPreset("unread", "notifications.view.unread", Filter: "isRead eq false"),
                    new ListPreset("byKind", "notifications.view.byKind", GroupBy: "notificationKind"),
                ],
                ArabicSearchFields: ["titleAr", "bodyAr"]),
                r => r.Id)
            .Column("titleEn", r => r.TitleEn)
            .Column("titleAr", r => r.TitleAr)
            .Column("bodyEn", r => r.BodyEn)
            .Column("bodyAr", r => r.BodyAr)
            .Column("notificationKind", r => r.Kind)
            .Column("isRead", r => r.ReadAt != null)
            .Column("createdAt", r => r.CreatedAt);
}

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
                    new ListColumn("mailStatus", "notifications.mail.status", ListColumnType.Choice, Sortable: true, Filterable: true, Groupable: true, Choices: Statuses, Width: ListColumnWidth.Narrow),
                    new ListColumn("mailKind", "notifications.column.kind", ListColumnType.Text, Sortable: true, Filterable: true, Groupable: true, Hidden: true),
                    new ListColumn("sentAt", "notifications.mail.sentAt", ListColumnType.DateTime, Sortable: true, Filterable: true),
                ],
                SearchFields: ["mailSubject", "mailTo"],
                DefaultSort: "-sentAt",
                Presets:
                [
                    new ListPreset("failed", "notifications.mail.view.failed", Filter: "mailStatus eq 'failed'"),
                    new ListPreset("byKind", "notifications.view.byKind", GroupBy: "mailKind"),
                ]),
                r => r.Id)
            .Column("mailSubject", r => r.Subject)
            .Column("mailTo", r => r.ToAddress)
            .Column("mailStatus", r => r.Status)
            .Column("mailKind", r => r.Kind)
            .Column("sentAt", r => r.CreatedAt);
}
