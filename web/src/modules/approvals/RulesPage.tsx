import { useEffect, useRef, useState } from "react";
import { api } from "../../kernel/api";
import { BooleanField, DecimalField, SelectField, TextAreaField, TextField } from "../../kernel/forms/fields";
import { FormSection, RecordForm, type RecordNavigation } from "../../kernel/forms/RecordForm";
import { newRecord, useRecordPanel } from "../../kernel/forms/recordPanel";
import { useRecordForm } from "../../kernel/forms/useRecordForm";
import { useI18n } from "../../kernel/i18n";
import { ListView } from "../../kernel/lists/ListView";
import { useSession } from "../../kernel/session";
import { useShortcut } from "../../kernel/shortcuts";
import { AmountText, useLocalized } from "./RequestsPage";
import type { Approver, ApproverChoices, RecordType, Rule, StepMode } from "./types";

type StepDraft = { stepName: string; mode: StepMode; approvers: Approver[] };
type Draft = { ruleName: string; recordType: string; isEnabled: boolean; priority: string; conditionKind: string; thresholdValue: string; note: string; steps: StepDraft[] };

/**
 * Approval rules: which records of a kind need approval (every one, or those from an amount) and the steps that approve them, in
 * order, each with its approvers (people or roles) and whether one of them or all must approve. Alt+N adds a rule.
 */
export function RulesPage() {
  const { t } = useI18n();
  const { can } = useSession();
  const localized = useLocalized();
  const panel = useRecordPanel(can("approvals.rules.create"));
  const latest = useRef({ startNew: panel.startNew });
  latest.current = { startNew: panel.startNew };
  useShortcut({ id: "approvals.rules.new", chord: "Alt+KeyN", labelKey: "approvals.rule.new", keywordsKey: "approvals.rule.newKeywords", groupKey: "approvals.shortcut.group", enabled: Boolean(panel.startNew), run: () => latest.current.startNew?.() });
  const [types, setTypes] = useState<RecordType[]>([]);
  useEffect(() => {
    const controller = new AbortController();
    api<RecordType[]>("GET", "/api/approvals/record-types", undefined, { signal: controller.signal }).then(setTypes, () => undefined);
    return () => controller.abort();
  }, []);
  return (
    <div className="ap-list">
      <ListView
        listKey="approvals.rules"
        titleKey="approvals.rules.title"
        countKey="approvals.rules.count"
        searchPlaceholderKey="approvals.rules.search"
        can={can}
        openOnClick
        reloadKey={panel.reload}
        openId={panel.openId}
        onOpenIdChange={panel.onOpenIdChange}
        renderRecord={(id, close, nav) => <RuleForm key={panel.formKey || id} id={id === newRecord ? null : id} nav={nav} types={types} onSaved={panel.saved} onClose={close} />}
        actions={
          panel.startNew && (
            <button type="button" className="button primary" onClick={panel.startNew} title={t("approvals.rule.newHint")} aria-keyshortcuts="Alt+N">
              {t("approvals.rule.new")}
            </button>
          )
        }
        renderCell={{
          ruleRecordType: (r) => localized(String(r.recordTypeNameEn ?? ""), String(r.recordTypeNameAr ?? "")),
          thresholdValue: (r) => <AmountText amount={r.thresholdValue as string | null} currency={r.thresholdCurrency as string | null} />,
        }}
      />
    </div>
  );
}

function ApproverPicker({ onPick, exclude }: { onPick: (a: Approver) => void; exclude: Approver[] }) {
  const { t } = useI18n();
  const localized = useLocalized();
  const [text, setText] = useState("");
  const [choices, setChoices] = useState<Approver[]>([]);
  const [open, setOpen] = useState(false);
  useEffect(() => {
    if (!open) return;
    const controller = new AbortController();
    const timer = window.setTimeout(() => {
      api<ApproverChoices>("GET", `/api/approvals/approvers?search=${encodeURIComponent(text)}`, undefined, { signal: controller.signal }).then(
        (found) => setChoices([...found.roles, ...found.people].filter((c) => !exclude.some((e) => e.kind === c.kind && e.id === c.id))),
        () => undefined,
      );
    }, 150);
    return () => {
      controller.abort();
      window.clearTimeout(timer);
    };
  }, [text, open, exclude]);
  return (
    <div className="ap-picker">
      <input
        type="search"
        value={text}
        placeholder={t("approvals.rule.addApprover")}
        aria-label={t("approvals.rule.addApprover")}
        onFocus={() => setOpen(true)}
        onChange={(e) => {
          setText(e.target.value);
          setOpen(true);
        }}
        onKeyDown={(e) => {
          if (e.key === "Enter" && choices[0]) {
            e.preventDefault();
            onPick(choices[0]);
            setText("");
          } else if (e.key === "Escape") setOpen(false);
        }}
      />
      {open && choices.length > 0 && (
        <ul className="ap-picker-list" role="listbox" aria-label={t("approvals.rule.approvers")}>
          {choices.map((c) => (
            <li key={`${c.kind}:${c.id}`}>
              <button
                type="button"
                role="option"
                aria-selected={false}
                className="button"
                onClick={() => {
                  onPick(c);
                  setText("");
                  setOpen(false);
                }}
              >
                {t(`approvals.approver.${c.kind}`)}: <bdi>{localized(c.nameEn, c.nameAr)}</bdi> {c.email && <span className="muted" dir="ltr">{c.email}</span>}
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

function RuleForm({ id, nav, types, onSaved, onClose }: { id: string | null; nav?: RecordNavigation; types: RecordType[]; onSaved: (id: string) => void; onClose: () => void }) {
  const { t } = useI18n();
  const { can } = useSession();
  const localized = useLocalized();
  const form = useRecordForm<Rule, Draft>(
    {
      load: id === null ? undefined : (signal) => api<Rule>("GET", `/api/approvals/rules/${id}`, undefined, { signal }),
      initial: (r) => ({
        ruleName: r?.ruleName ?? "",
        recordType: r?.recordType ?? types[0]?.key ?? "",
        isEnabled: r?.isEnabled ?? true,
        priority: String(r?.priority ?? 100),
        conditionKind: r?.conditionKind ?? "amountAtLeast",
        thresholdValue: r?.thresholdValue ?? "",
        note: r?.note ?? "",
        steps: r ? r.steps.map((s) => ({ stepName: s.stepName, mode: s.mode, approvers: s.approvers })) : [{ stepName: "", mode: "any", approvers: [] }],
      }),
      canEdit: id === null ? can("approvals.rules.create") : can("approvals.rules.update"),
      save: (d, rule) => {
        const body = {
          ruleName: d.ruleName.trim() || null,
          recordType: d.recordType || null,
          isEnabled: d.isEnabled,
          priority: d.priority.trim() === "" ? null : Number(d.priority),
          conditionKind: d.conditionKind,
          // Sent with the condition "always" too: the rule keeps it, unused, for when the condition goes back to an amount.
          thresholdValue: d.thresholdValue.trim() === "" ? null : d.thresholdValue.trim(),
          note: d.note.trim() || null,
          steps: d.steps.map((s) => ({ stepName: s.stepName.trim() || null, mode: s.mode, roleIds: s.approvers.filter((a) => a.kind === "role").map((a) => a.id), userIds: s.approvers.filter((a) => a.kind === "user").map((a) => a.id) })),
        };
        return rule === null ? api<Rule>("POST", "/api/approvals/rules", body) : api<Rule>("PUT", `/api/approvals/rules/${rule.id}`, { ...body, version: rule.version });
      },
      onSaved: (saved) => onSaved(saved.id),
      fieldOf: (name) => (name.startsWith("steps") ? "steps" : undefined),
    },
    id,
  );
  const bind = form.bind;
  const draft = form.draft;
  const readOnly = form.readOnly;
  const setStep = (index: number, change: Partial<StepDraft>) => form.update((d) => ({ ...d, steps: d.steps.map((s, i) => (i === index ? { ...s, ...change } : s)) }));
  const move = (index: number, by: number) =>
    form.update((d) => {
      const steps = [...d.steps];
      const target = index + by;
      if (target < 0 || target >= steps.length) return d;
      [steps[index], steps[target]] = [steps[target]!, steps[index]!];
      return { ...d, steps };
    });
  const type = types.find((k) => k.key === draft.recordType);
  const kindOptions = [
    { value: "always", label: t("approvals.condition.always") },
    ...(type?.hasAmount === false ? [] : [{ value: "amountAtLeast", label: t("approvals.condition.amountAtLeast") }, { value: "amountAbove", label: t("approvals.condition.amountAbove") }]),
  ];
  const stepErrors = form.errors.steps ?? [];
  return (
    <RecordForm form={form} record={{ type: "approvals.rules", id }} label={t("approvals.rule.form")} title={form.record ? form.record.ruleName : t("approvals.rule.new")} onClose={onClose} nav={nav}>
      <FormSection title={t("approvals.rule.general")}>
        <TextField field={bind("ruleName")} label={t("approvals.rule.name")} maxLength={120} autoFocus={id === null} />
        <SelectField field={bind("recordType")} label={t("approvals.rule.recordType")} options={types.map((k) => ({ value: k.key, label: localized(k.nameEn, k.nameAr) }))} />
        <SelectField field={bind("conditionKind") as never} label={t("approvals.rule.condition")} options={kindOptions} />
        {draft.conditionKind !== "always" && <DecimalField field={bind("thresholdValue")} label={t("approvals.rule.threshold")} scale={2} hint={t("approvals.rule.thresholdHint", { currency: form.record?.thresholdCurrency ?? "AED" })} />}
        <TextField field={bind("priority")} label={t("approvals.rule.priority")} inputMode="numeric" hint={t("approvals.rule.priorityHint")} />
        <BooleanField field={bind("isEnabled")} label={t("approvals.rule.enabled")} />
        <TextAreaField field={bind("note")} label={t("approvals.rule.note")} rows={2} maxLength={500} />
      </FormSection>
      <FormSection title={t("approvals.rule.steps")}>
        <p className="muted">{t("approvals.rule.stepsHint")}</p>
        {stepErrors.map((message) => (
          <div key={message} className="alert" role="alert">
            {message}
          </div>
        ))}
        {draft.steps.map((s, i) => (
          <div className="ap-editor-step" key={i} role="group" aria-label={t("approvals.rule.stepN", { n: String(i + 1) })}>
            <TextField
              field={{ name: `step${i}`, value: s.stepName, onChange: (v: string) => setStep(i, { stepName: v }), errors: [], readOnly }}
              label={t("approvals.rule.stepName", { n: String(i + 1) })}
              maxLength={120}
            />
            <SelectField
              field={{ name: `mode${i}`, value: s.mode, onChange: (v: string) => setStep(i, { mode: v as StepMode }), errors: [], readOnly }}
              label={t("approvals.rule.mode")}
              options={[{ value: "any", label: t("approvals.mode.any") }, { value: "all", label: t("approvals.mode.all") }]}
            />
            <div className="ap-editor-approvers" aria-label={t("approvals.rule.approvers")}>
              {s.approvers.map((a) => (
                <span className="ap-chip" key={`${a.kind}:${a.id}`}>
                  {t(`approvals.approver.${a.kind}`)}: <bdi>{localized(a.nameEn, a.nameAr)}</bdi>
                  {!readOnly && (
                    <button type="button" aria-label={t("approvals.rule.removeApprover", { name: localized(a.nameEn, a.nameAr) })} onClick={() => setStep(i, { approvers: s.approvers.filter((x) => !(x.kind === a.kind && x.id === a.id)) })}>
                      ×
                    </button>
                  )}
                </span>
              ))}
              {!readOnly && <ApproverPicker exclude={s.approvers} onPick={(a) => setStep(i, { approvers: [...s.approvers, a] })} />}
            </div>
            {!readOnly && (
              <div className="ap-decide-actions">
                <button type="button" className="button" disabled={i === 0} onClick={() => move(i, -1)}>{t("approvals.rule.moveUp")}</button>
                <button type="button" className="button" disabled={i === draft.steps.length - 1} onClick={() => move(i, 1)}>{t("approvals.rule.moveDown")}</button>
                <button type="button" className="button danger" disabled={draft.steps.length === 1} onClick={() => form.update((d) => ({ ...d, steps: d.steps.filter((_, k) => k !== i) }))}>{t("approvals.rule.removeStep")}</button>
              </div>
            )}
          </div>
        ))}
        {!readOnly && draft.steps.length < 10 && (
          <button type="button" className="button" onClick={() => form.update((d) => ({ ...d, steps: [...d.steps, { stepName: "", mode: "any", approvers: [] }] }))}>
            {t("approvals.rule.addStep")}
          </button>
        )}
      </FormSection>
    </RecordForm>
  );
}
