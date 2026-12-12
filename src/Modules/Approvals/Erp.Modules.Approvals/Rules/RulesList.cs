using Erp.Kernel.Lists;
using Erp.Modules.Approvals.Contracts;

namespace Erp.Modules.Approvals.Rules;

/// <summary>The approval rules list over <c>approvals.rules</c>: in the order the rules are tried; search on name and kind of record;
/// filter by kind, condition, amount, whether it is on.</summary>
internal static class RulesList
{
    public const string Key = "approvals.rules";

    public static readonly IReadOnlyList<ListChoice> Conditions =
    [
        new(ConditionKinds.Always, "approvals.condition.always"),
        new(ConditionKinds.AmountAtLeast, "approvals.condition.amountAtLeast"),
        new(ConditionKinds.AmountAbove, "approvals.condition.amountAbove"),
    ];

    public static ListBinding<ApprovalRule> Create() =>
        ListBinding<ApprovalRule>.For(new ListDefinition(
                Key, "approvals.rules.title", ApprovalsPermissions.RulesRead, "/api/approvals/rules",
                [
                    new ListColumn("ruleName", "approvals.rule.name", ListColumnType.Text, Sortable: true, Filterable: true, Width: ListColumnWidth.Wide),
                    new ListColumn("ruleRecordType", "approvals.rule.recordType", ListColumnType.Text, Sortable: true, Filterable: true, Groupable: true),
                    new ListColumn("conditionKind", "approvals.rule.condition", ListColumnType.Choice, Sortable: true, Filterable: true, Groupable: true, Choices: Conditions),
                    new ListColumn("thresholdValue", "approvals.rule.threshold", ListColumnType.Money, Sortable: true, Filterable: true, CurrencyField: "thresholdCurrency"),
                    new ListColumn("thresholdCurrency", "approvals.rule.thresholdCurrency", ListColumnType.Text, Hidden: true, Width: ListColumnWidth.Narrow),
                    new ListColumn("rulePriority", "approvals.rule.priority", ListColumnType.Number, Sortable: true, Filterable: true, Width: ListColumnWidth.Narrow),
                    new ListColumn("isEnabled", "approvals.rule.enabled", ListColumnType.Boolean, Sortable: true, Filterable: true, Groupable: true,
                        TrueLabelKey: "approvals.rule.on", FalseLabelKey: "approvals.rule.off", Width: ListColumnWidth.Narrow),
                ],
                SearchFields: ["ruleName", "ruleRecordType"],
                DefaultSort: "rulePriority",
                Presets:
                [
                    new ListPreset("on", "approvals.view.on", Filter: "isEnabled eq true"),
                    new ListPreset("off", "approvals.view.off", Filter: "isEnabled eq false"),
                ]),
                r => r.Id)
            .Column("ruleName", r => r.Name)
            .Column("ruleRecordType", r => r.RecordType)
            .Column("conditionKind", r => r.ConditionKind)
            .Column("thresholdValue", r => r.ThresholdValue)
            .Column("thresholdCurrency", r => r.ThresholdCurrency)
            .Column("rulePriority", r => r.Priority)
            .Column("isEnabled", r => r.IsEnabled);
}
