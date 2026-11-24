using Erp.Kernel.Lists;
using Erp.Modules.Approvals.Contracts;

namespace Erp.Modules.Approvals.Delegations;

/// <summary>The stand-ins the caller gave or received over <c>approvals.delegations</c>: the latest start first; filter by who, dates and whether it is on.</summary>
internal static class DelegationsList
{
    public const string Key = "approvals.delegations";

    public static ListBinding<ApprovalDelegation> Create() =>
        ListBinding<ApprovalDelegation>.For(new ListDefinition(
                Key, "approvals.delegations.title", ApprovalsPermissions.DelegationsRead, "/api/approvals/delegations",
                [
                    new ListColumn("fromUser", "approvals.delegation.from", ListColumnType.Reference, Filterable: true, LabelField: "fromUserName"),
                    new ListColumn("toUser", "approvals.delegation.to", ListColumnType.Reference, Filterable: true, LabelField: "toUserName"),
                    new ListColumn("startsOn", "approvals.delegation.startsOn", ListColumnType.Date, Sortable: true, Filterable: true, Width: ListColumnWidth.Narrow),
                    new ListColumn("endsOn", "approvals.delegation.endsOn", ListColumnType.Date, Sortable: true, Filterable: true, Width: ListColumnWidth.Narrow),
                    new ListColumn("isEnabled", "approvals.delegation.enabled", ListColumnType.Boolean, Sortable: true, Filterable: true, Groupable: true,
                        TrueLabelKey: "approvals.delegation.on", FalseLabelKey: "approvals.delegation.off", Width: ListColumnWidth.Narrow),
                    new ListColumn("delegationNote", "approvals.delegation.note", ListColumnType.Text, Filterable: true, Hidden: true, Width: ListColumnWidth.Wide),
                ],
                SearchFields: ["delegationNote"],
                DefaultSort: "-startsOn",
                Presets:
                [
                    new ListPreset("on", "approvals.view.on", Filter: "isEnabled eq true"),
                ]),
                r => r.Id)
            .Column("fromUser", r => r.FromUserId)
            .Column("toUser", r => r.ToUserId)
            .Column("startsOn", r => r.StartsOn)
            .Column("endsOn", r => r.EndsOn)
            .Column("isEnabled", r => r.IsEnabled)
            .Column("delegationNote", r => r.Note);
}
