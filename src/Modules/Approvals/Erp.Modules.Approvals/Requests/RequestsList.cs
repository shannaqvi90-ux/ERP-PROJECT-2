using Erp.Kernel.Lists;
using Erp.Modules.Approvals.Contracts;

namespace Erp.Modules.Approvals.Requests;

/// <summary>
/// The approval requests list over <c>approvals.requests</c> (every request of the workspace) and the inbox over the same rows
/// narrowed to the ones waiting for the caller (or for someone the caller stands in for): search on the record's title in both
/// languages and the submitter; filter by kind, status, amount and when; group by status or kind. The inbox shows the longest waiting first.
/// </summary>
internal static class RequestsList
{
    public const string Key = "approvals.requests";

    public static readonly IReadOnlyList<ListChoice> Statuses =
    [
        new(RequestStatus.Pending, "approvals.status.pending"),
        new(RequestStatus.Approved, "approvals.status.approved"),
        new(RequestStatus.Rejected, "approvals.status.rejected"),
        new(RequestStatus.Recalled, "approvals.status.recalled"),
    ];

    internal static IReadOnlyList<ListColumn> Columns(bool inbox) =>
    [
        new("recordTitleEn", "approvals.request.record", ListColumnType.Text, Sortable: true, Filterable: true, ArabicField: "recordTitleAr", Width: ListColumnWidth.Wide),
        new("recordTitleAr", "approvals.request.recordAr", ListColumnType.Text, Filterable: true, Hidden: true),
        new("requestType", "approvals.request.type", ListColumnType.Text, Sortable: true, Filterable: true, Groupable: true),
        new("requestAmount", "approvals.request.amount", ListColumnType.Money, Sortable: false, Filterable: true, CurrencyField: "requestCurrency"),
        new("requestCurrency", "approvals.request.currency", ListColumnType.Text, Hidden: true, Width: ListColumnWidth.Narrow),
        new("requestStatus", "approvals.request.status", ListColumnType.Choice, Sortable: true, Filterable: true, Groupable: true, Choices: Statuses, Width: ListColumnWidth.Narrow, Hidden: inbox),
        new("submittedByEn", "approvals.request.submittedBy", ListColumnType.Text, Sortable: true, Filterable: true, ArabicField: "submittedByAr"),
        new("submittedByAr", "approvals.request.submittedByAr", ListColumnType.Text, Filterable: true, Hidden: true),
        new("submittedAt", "approvals.request.submittedAt", ListColumnType.DateTime, Sortable: true, Filterable: true),
        new("decidedAt", "approvals.request.decidedAt", ListColumnType.DateTime, Sortable: !inbox, Filterable: !inbox, Hidden: true),
    ];

    internal static ListBinding<ApprovalRequest> Bind(ListDefinition definition) =>
        ListBinding<ApprovalRequest>.For(definition, r => r.Id)
            .Column("recordTitleEn", r => r.RecordTitleEn)
            .Column("recordTitleAr", r => r.RecordTitleAr)
            .Column("requestType", r => r.RecordType)
            .Column("requestAmount", r => r.SubjectAmount)
            .Column("requestCurrency", r => r.SubjectCurrency)
            .Column("requestStatus", r => r.Status)
            .Column("submittedByEn", r => r.SubmittedByNameEn)
            .Column("submittedByAr", r => r.SubmittedByNameAr)
            .Column("submittedAt", r => r.SubmittedAt)
            .Column("decidedAt", r => r.DecidedAt);

    public static ListBinding<ApprovalRequest> Create() =>
        Bind(new ListDefinition(
            Key, "approvals.requests.title", ApprovalsPermissions.RequestsRead, "/api/approvals/requests", Columns(false),
            SearchFields: ["recordTitleEn", "recordTitleAr", "submittedByEn", "submittedByAr"],
            DefaultSort: "-submittedAt",
            Presets:
            [
                new ListPreset("pending", "approvals.view.pending", Filter: "requestStatus eq 'pending'", Sort: "submittedAt"),
                new ListPreset("rejected", "approvals.view.rejected", Filter: "requestStatus eq 'rejected'"),
                new ListPreset("byStatus", "approvals.view.byStatus", GroupBy: "requestStatus"),
                new ListPreset("byType", "approvals.view.byType", GroupBy: "requestType"),
            ],
            ArabicSearchFields: ["recordTitleAr", "submittedByAr"]));
}

internal static class InboxList
{
    public const string Key = "approvals.inbox";

    public static ListBinding<ApprovalRequest> Create() =>
        RequestsList.Bind(new ListDefinition(
            Key, "approvals.inbox.title", ApprovalsPermissions.InboxRead, "/api/approvals/inbox", RequestsList.Columns(true),
            SearchFields: ["recordTitleEn", "recordTitleAr", "submittedByEn", "submittedByAr"],
            DefaultSort: "submittedAt",
            Presets:
            [
                new ListPreset("byType", "approvals.view.byType", GroupBy: "requestType"),
            ],
            ArabicSearchFields: ["recordTitleAr", "submittedByAr"]));
}
