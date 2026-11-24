using Erp.Kernel.Lists;
using Erp.Modules.Approvals.Contracts;

namespace Erp.Modules.Approvals.Demo;

/// <summary>The demo purchase requests over <c>approvals.demo_requests</c>: newest first; search on the title; filter by status and amount.</summary>
internal static class DemoList
{
    public const string Key = "approvals.demo";

    public static readonly IReadOnlyList<ListChoice> Statuses =
    [
        new(DemoStatuses.Draft, "approvals.demo.status.draft"),
        new(DemoStatuses.Pending, "approvals.demo.status.pending"),
        new(DemoStatuses.Approved, "approvals.demo.status.approved"),
        new(DemoStatuses.Rejected, "approvals.demo.status.rejected"),
    ];

    public static ListBinding<DemoRequest> Create() =>
        ListBinding<DemoRequest>.For(new ListDefinition(
                Key, "approvals.demo.title", ApprovalsPermissions.DemoRead, "/api/approvals/demo",
                [
                    new ListColumn("demoTitle", "approvals.demo.name", ListColumnType.Text, Sortable: true, Filterable: true, Width: ListColumnWidth.Wide),
                    new ListColumn("demoStatus", "approvals.demo.status", ListColumnType.Choice, Sortable: true, Filterable: true, Groupable: true, Choices: Statuses, Width: ListColumnWidth.Narrow),
                    new ListColumn("demoTotal", "approvals.demo.total", ListColumnType.Money, Sortable: true, Filterable: true, CurrencyField: "demoCurrency"),
                    new ListColumn("demoCurrency", "approvals.demo.currency", ListColumnType.Text, Hidden: true, Width: ListColumnWidth.Narrow),
                    new ListColumn("createdAt", "approvals.demo.createdAt", ListColumnType.DateTime, Sortable: true, Filterable: true),
                ],
                SearchFields: ["demoTitle"],
                DefaultSort: "-createdAt",
                Presets:
                [
                    new ListPreset("draft", "approvals.demo.view.draft", Filter: "demoStatus eq 'draft'"),
                    new ListPreset("pending", "approvals.demo.view.pending", Filter: "demoStatus eq 'pending'"),
                    new ListPreset("byStatus", "approvals.view.byStatus", GroupBy: "demoStatus"),
                ]),
                r => r.Id)
            .Column("demoTitle", r => r.Title)
            .Column("demoStatus", r => r.Status)
            .Column("demoTotal", r => r.Total.Amount)
            .Column("demoCurrency", r => r.Total.Currency)
            .Column("createdAt", r => r.CreatedAt);
}
