import { useCallback, useEffect, useRef, useState } from "react";
import { api, ApiError } from "../../kernel/api";
import { MoneyField, TextAreaField, TextField } from "../../kernel/forms/fields";
import { FormSection, RecordForm, type RecordNavigation } from "../../kernel/forms/RecordForm";
import { newRecord, useRecordPanel } from "../../kernel/forms/recordPanel";
import { useRecordForm, type FieldBinding } from "../../kernel/forms/useRecordForm";
import { useI18n } from "../../kernel/i18n";
import { ListView } from "../../kernel/lists/ListView";
import { Link } from "../../kernel/router";
import { useSession } from "../../kernel/session";
import { useShortcut } from "../../kernel/shortcuts";
import { AmountText, DateTimeText, StatusBadge, useLocalized } from "./RequestsPage";
import { approvalsChanged, type ApprovalRequest, type Demo, type RecordApproval } from "./types";

type Draft = { title: string; note: string; amount: string; currency: string };

const currencies = ["AED", "USD", "EUR", "GBP", "SAR", "INR", "PKR"];

/**
 * Demo purchase requests: the kind of record that exercises approvals until business modules arrive. A draft is written here and
 * sent for approval (Alt+S); while it waits it is locked, and once approved or rejected the form says so.
 */
export function DemoPage() {
  const { t } = useI18n();
  const { can } = useSession();
  const panel = useRecordPanel(can("approvals.demo.create"));
  const latest = useRef({ startNew: panel.startNew });
  latest.current = { startNew: panel.startNew };
  useShortcut({ id: "approvals.demo.new", chord: "Alt+KeyN", labelKey: "approvals.demo.new", keywordsKey: "approvals.demo.newKeywords", groupKey: "approvals.shortcut.group", enabled: Boolean(panel.startNew), run: () => latest.current.startNew?.() });
  useEffect(() => {
    const onChanged = () => panel.refresh();
    window.addEventListener(approvalsChanged, onChanged);
    return () => window.removeEventListener(approvalsChanged, onChanged);
  }, [panel.refresh]);
  return (
    <div className="ap-list">
      <ListView
        listKey="approvals.demo"
        titleKey="approvals.demo.title"
        countKey="approvals.demo.count"
        searchPlaceholderKey="approvals.demo.search"
        can={can}
        openOnClick
        reloadKey={panel.reload}
        openId={panel.openId}
        onOpenIdChange={panel.onOpenIdChange}
        renderRecord={(id, close, nav) => <DemoForm key={panel.formKey || id} id={id === newRecord ? null : id} nav={nav} onSaved={panel.saved} onClose={close} />}
        actions={
          panel.startNew && (
            <button type="button" className="button primary" onClick={panel.startNew} title={t("approvals.demo.newHint")} aria-keyshortcuts="Alt+N">
              {t("approvals.demo.new")}
            </button>
          )
        }
        renderCell={{
          demoStatus: (r) => <StatusBadge status={String(r.demoStatus) === "draft" ? "draft" : String(r.demoStatus)} />,
          demoTotal: (r) => <AmountText amount={r.demoTotal as string} currency={r.demoCurrency as string} />,
          createdAt: (r) => <DateTimeText value={r.createdAt as string} />,
        }}
      />
    </div>
  );
}

function DemoForm({ id, nav, onSaved, onClose }: { id: string | null; nav?: RecordNavigation; onSaved: (id: string) => void; onClose: () => void }) {
  const { t } = useI18n();
  const { can } = useSession();
  const current = useRef<Demo | null>(null);
  const form = useRecordForm<Demo, Draft>(
    {
      load: id === null ? undefined : (signal) => api<Demo>("GET", `/api/approvals/demo/${id}`, undefined, { signal }),
      initial: (d) => ({ title: d?.title ?? "", note: d?.note ?? "", amount: d?.amount ?? "", currency: d?.currency ?? "AED" }),
      canEdit: id === null ? can("approvals.demo.create") : can("approvals.demo.update") && current.current?.canUpdate !== false,
      save: (d, demo) => {
        const body = { title: d.title.trim() || null, note: d.note.trim() || null, amount: d.amount === "" ? null : d.amount, currency: d.currency || null };
        return demo === null ? api<Demo>("POST", "/api/approvals/demo", body) : api<Demo>("PUT", `/api/approvals/demo/${demo.id}`, { ...body, version: demo.version });
      },
      onSaved: (saved) => onSaved(saved.id),
    },
    id,
  );
  current.current = form.record;
  const demo = form.record;
  const bind = form.bind;
  const readOnlyReason = demo && !demo.canUpdate ? t(demo.locked ? "approvals.demo.lockedReason" : "approvals.demo.notEditable") : undefined;
  return (
    <RecordForm form={form} record={{ type: "approvals.demo_requests", id }} label={t("approvals.demo.form")} title={demo ? demo.title : t("approvals.demo.new")} subtitle={demo ? <StatusBadge status={demo.status} /> : undefined} readOnlyReason={readOnlyReason} onClose={onClose} nav={nav}>
      <FormSection title={t("approvals.demo.general")}>
        <TextField field={bind("title")} label={t("approvals.demo.name")} maxLength={300} autoFocus={id === null} />
        <MoneyField amount={bind("amount")} currency={bind("currency")} currencies={currencies} label={t("approvals.demo.total")} />
        <TextAreaField field={bind("note")} label={t("approvals.demo.note")} rows={2} maxLength={500} />
        {demo && demo.currency !== demo.baseCurrency && (
          <p className="muted">
            {t("approvals.demo.converted", { rate: demo.exchangeRate })} <AmountText amount={demo.baseAmount} currency={demo.baseCurrency} />
          </p>
        )}
      </FormSection>
      {demo && <ApprovalSection demo={demo} dirty={form.dirty} onChanged={() => form.reload()} />}
    </RecordForm>
  );
}

/** What the record's approval looks like and the way to send it: the latest request, who it waits for, and Send for approval (Alt+S). */
function ApprovalSection({ demo, dirty, onChanged }: { demo: Demo; dirty: boolean; onChanged: () => void }) {
  const { t } = useI18n();
  const localized = useLocalized();
  const [state, setState] = useState<RecordApproval | null>(null);
  const [comment, setComment] = useState("");
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const load = useCallback(() => {
    api<RecordApproval>("GET", `/api/approvals/requests/for-record?recordType=approvals.demo_requests&recordId=${demo.id}`).then(setState, () => setState(null));
  }, [demo.id, demo.status, demo.version]);
  useEffect(load, [load]);
  const canSend = Boolean(state?.canSubmit && (demo.status === "draft" || demo.status === "rejected") && !dirty);
  const send = useCallback(async () => {
    if (busy) return;
    setBusy(true);
    setProblem(null);
    try {
      await api<ApprovalRequest>("POST", "/api/approvals/requests", { recordType: "approvals.demo_requests", recordId: demo.id, comment: comment.trim() || null });
      setComment("");
      window.dispatchEvent(new Event(approvalsChanged));
      onChanged();
    } catch (e) {
      setProblem(e instanceof ApiError || e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  }, [busy, demo.id, comment, onChanged]);
  const latest = useRef(send);
  latest.current = send;
  useShortcut({ id: "approvals.demo.send", chord: "Alt+KeyS", labelKey: "approvals.demo.send", keywordsKey: "approvals.demo.sendKeywords", groupKey: "approvals.shortcut.group", enabled: canSend, run: () => void latest.current() });
  const commentField: FieldBinding<string> = { name: "comment", value: comment, onChange: setComment, errors: [], readOnly: false };
  const request = state?.latest ?? null;
  return (
    <FormSection title={t("approvals.demo.approval")}>
      {problem && (
        <div className="alert" role="alert">
          {problem}
        </div>
      )}
      {request ? (
        <p data-testid="approval-state">
          <StatusBadge status={request.status} />{" "}
          {request.status === "pending" && t("approvals.demo.waitingFor", { people: waiting(request, localized) })}
          {request.status === "rejected" && request.decisionComment && <span> — {request.decisionComment}</span>}{" "}
          <Link to={`/approvals/requests/${request.id}`}>{t("approvals.demo.openRequest")}</Link>
        </p>
      ) : (
        <p className="muted">{t("approvals.demo.notSent")}</p>
      )}
      {canSend && (
        <>
          <TextAreaField field={commentField} label={t("approvals.demo.sendComment")} rows={2} />
          <button type="button" className="button primary" disabled={busy} onClick={() => void send()} aria-keyshortcuts="Alt+S" title={t("approvals.demo.sendHint")}>
            {t("approvals.demo.send")}
          </button>
        </>
      )}
      {state?.canSubmit && (demo.status === "draft" || demo.status === "rejected") && dirty && <p className="muted">{t("approvals.demo.saveFirst")}</p>}
    </FormSection>
  );
}

function waiting(request: ApprovalRequest, localized: (en: string | null, ar: string | null) => string): string {
  const open = request.steps.filter((s) => s.status === "active").flatMap((s) => s.tasks.filter((x) => x.status === "open"));
  return open.map((x) => localized(x.nameEn, x.nameAr)).join(", ");
}
