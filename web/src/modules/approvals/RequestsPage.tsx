import { useCallback, useEffect, useRef, useState } from "react";
import { api, ApiError } from "../../kernel/api";
import { TextAreaField } from "../../kernel/forms/fields";
import { FormSection, RecordForm, type RecordNavigation } from "../../kernel/forms/RecordForm";
import { useRecordPanel } from "../../kernel/forms/recordPanel";
import { useRecordForm, type FieldBinding } from "../../kernel/forms/useRecordForm";
import { useI18n } from "../../kernel/i18n";
import { ListView } from "../../kernel/lists/ListView";
import { Link } from "../../kernel/router";
import { useSession } from "../../kernel/session";
import { useShortcut } from "../../kernel/shortcuts";
import { approvalsChanged, type ApprovalRequest } from "./types";

/** Text in the screen's language, falling back to the other one. */
export function useLocalized() {
  const { language } = useI18n();
  return (en: string | null | undefined, ar: string | null | undefined) => (language === "ar" ? ar || en || "" : en || ar || "");
}

/** The status word with a colour that is never the only sign of it. */
export function StatusBadge({ status }: { status: string }) {
  const { t } = useI18n();
  return <span className={`ap-status ap-status-${status}`}>{t(`approvals.status.${status}`)}</span>;
}

export function DateTimeText({ value }: { value: string | null | undefined }) {
  const { formatDateTime } = useI18n();
  return <span>{value ? formatDateTime(value) : ""}</span>;
}

/** An amount with its currency in the screen's digits; nothing for a record without one. */
export function AmountText({ amount, currency }: { amount: string | null | undefined; currency: string | null | undefined }) {
  const { format } = useI18n();
  return amount && currency ? <span className="num" dir="ltr">{format.amount(amount, currency)}</span> : null;
}

const noDraft = {} as Record<string, never>;

/**
 * Approval requests. <c>inbox</c>: what waits for the caller, the longest waiting first; opening one shows the record, its
 * amount, the steps and who is asked, and offers Approve (Alt+V) and Reject (Alt+X, with a reason). Otherwise: every request
 * of the workspace, with Recall (Alt+T) for the person who sent one that still waits.
 */
export function RequestsScreen({ inbox }: { inbox: boolean }) {
  const { can } = useSession();
  const panel = useRecordPanel(false);
  const localized = useLocalized();
  useEffect(() => {
    const onChanged = () => panel.refresh();
    window.addEventListener(approvalsChanged, onChanged);
    return () => window.removeEventListener(approvalsChanged, onChanged);
  }, [panel.refresh]);
  return (
    <div className="ap-list">
      <ListView
        listKey={inbox ? "approvals.inbox" : "approvals.requests"}
        titleKey={inbox ? "approvals.inbox.title" : "approvals.requests.title"}
        countKey={inbox ? "approvals.inbox.count" : "approvals.requests.count"}
        searchPlaceholderKey={inbox ? "approvals.inbox.search" : "approvals.requests.search"}
        can={can}
        openOnClick
        reloadKey={panel.reload}
        openId={panel.openId}
        onOpenIdChange={panel.onOpenIdChange}
        renderRecord={(id, close, nav) => <RequestPanel key={id} id={id} inbox={inbox} nav={nav} onChanged={panel.refresh} onClose={close} />}
        renderCell={{
          recordTitleEn: (r) => localized(String(r.recordTitleEn ?? ""), String(r.recordTitleAr ?? "")),
          requestType: (r) => localized(String(r.typeNameEn ?? ""), String(r.typeNameAr ?? "")),
          requestAmount: (r) => <AmountText amount={r.requestAmount as string | null} currency={r.requestCurrency as string | null} />,
          requestStatus: (r) => <StatusBadge status={String(r.requestStatus)} />,
          submittedByEn: (r) => localized(String(r.submittedByEn ?? ""), String(r.submittedByAr ?? "")),
          submittedAt: (r) => <DateTimeText value={r.submittedAt as string} />,
          decidedAt: (r) => <DateTimeText value={r.decidedAt as string | null} />,
        }}
      />
    </div>
  );
}

/** One request: the record, who sent it and why, the steps and the people asked, the history, and what the caller may do. */
export function RequestPanel({ id, inbox, nav, onChanged, onClose }: { id: string; inbox: boolean; nav?: RecordNavigation; onChanged: () => void; onClose: () => void }) {
  const { t } = useI18n();
  const localized = useLocalized();
  const [comment, setComment] = useState("");
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const [commentErrors, setCommentErrors] = useState<string[]>([]);
  const form = useRecordForm<ApprovalRequest, Record<string, never>>(
    {
      load: (signal) => api<ApprovalRequest>("GET", inbox ? `/api/approvals/inbox/${id}` : `/api/approvals/requests/${id}`, undefined, { signal }),
      initial: () => noDraft,
      canEdit: false,
      save: (_draft, record) => Promise.resolve(record as ApprovalRequest),
    },
    id,
  );
  const request = form.record;
  const { adopt } = form;

  const decide = useCallback(
    async (what: "approve" | "reject" | "recall") => {
      if (busy) return;
      if (what === "reject" && comment.trim() === "") {
        setCommentErrors([t("approvals.reject.needsComment")]);
        return;
      }
      setBusy(true);
      setProblem(null);
      setCommentErrors([]);
      try {
        const next = await api<ApprovalRequest>("POST", `/api/approvals/requests/${id}/${what}`, { comment: comment.trim() || null });
        setComment("");
        adopt(next);
        window.dispatchEvent(new Event(approvalsChanged));
        onChanged();
      } catch (e) {
        if (e instanceof ApiError && e.fieldErrors.comment) setCommentErrors(e.fieldErrors.comment.map((f) => f.message));
        else setProblem(e instanceof ApiError || e instanceof Error ? e.message : String(e));
      } finally {
        setBusy(false);
      }
    },
    [busy, comment, id, adopt, onChanged, t],
  );
  const latest = useRef(decide);
  latest.current = decide;
  useShortcut({ id: "approvals.panel.approve", chord: "Alt+KeyV", labelKey: "approvals.approve", keywordsKey: "approvals.approveKeywords", groupKey: "approvals.shortcut.group", enabled: Boolean(request?.canDecide), run: () => void latest.current("approve") });
  useShortcut({ id: "approvals.panel.reject", chord: "Alt+KeyX", labelKey: "approvals.reject", keywordsKey: "approvals.rejectKeywords", groupKey: "approvals.shortcut.group", enabled: Boolean(request?.canDecide), run: () => void latest.current("reject") });
  useShortcut({ id: "approvals.panel.recall", chord: "Alt+KeyT", labelKey: "approvals.recall", keywordsKey: "approvals.recallKeywords", groupKey: "approvals.shortcut.group", enabled: Boolean(request?.canRecall), run: () => void latest.current("recall") });

  const commentField: FieldBinding<string> = { name: "comment", value: comment, onChange: setComment, errors: commentErrors, readOnly: false };
  return (
    <RecordForm
      form={form}
      record={{ type: "approvals.requests", id }}
      label={t("approvals.request.form")}
      title={request ? localized(request.recordTitleEn, request.recordTitleAr) : ""}
      subtitle={request ? <StatusBadge status={request.status} /> : undefined}
      readOnlyReason={t("approvals.request.readOnly")}
      onClose={onClose}
      nav={nav}
      actions={
        request?.canRecall && (
          <button type="button" className="button" disabled={busy} onClick={() => void decide("recall")} title={t("approvals.recall.hint")} aria-keyshortcuts="Alt+T">
            {t("approvals.recall")}
          </button>
        )
      }
    >
      {problem && (
        <div className="alert" role="alert">
          {problem}
        </div>
      )}
      {request && (
        <>
          {request.canDecide && (
            <div className="ap-decide" role="group" aria-label={t("approvals.decide.title")} data-testid="decide">
              <TextAreaField field={commentField} label={t("approvals.decide.comment")} rows={2} hint={t("approvals.decide.commentHint")} />
              <div className="ap-decide-actions">
                <button type="button" className="button primary" disabled={busy} onClick={() => void decide("approve")} title={t("approvals.approve.hint")} aria-keyshortcuts="Alt+V" data-testid="approve">
                  {t("approvals.approve")}
                </button>
                <button type="button" className="button danger" disabled={busy} onClick={() => void decide("reject")} title={t("approvals.reject.hint")} aria-keyshortcuts="Alt+X" data-testid="reject">
                  {t("approvals.reject")}
                </button>
              </div>
            </div>
          )}
          <FormSection title={t("approvals.request.summary")}>
            <dl className="ap-facts">
              <dt>{t("approvals.request.record")}</dt>
              <dd>
                {request.recordRoute ? <Link to={request.recordRoute}>{localized(request.recordTitleEn, request.recordTitleAr)}</Link> : localized(request.recordTitleEn, request.recordTitleAr)}{" "}
                <span className="muted">({localized(request.typeNameEn, request.typeNameAr)})</span>
              </dd>
              {request.amount && (
                <>
                  <dt>{t("approvals.request.amount")}</dt>
                  <dd>
                    <AmountText amount={request.amount} currency={request.currency} />
                    {request.currency !== request.baseCurrency && request.baseAmount && (
                      <span className="muted"> ≈ <AmountText amount={request.baseAmount} currency={request.baseCurrency} /></span>
                    )}
                  </dd>
                </>
              )}
              <dt>{t("approvals.request.submittedBy")}</dt>
              <dd>{localized(request.submittedByNameEn, request.submittedByNameAr)}</dd>
              <dt>{t("approvals.request.submittedAt")}</dt>
              <dd data-testid="request-submitted"><DateTimeText value={request.submittedAt} /></dd>
              <dt>{t("approvals.request.status")}</dt>
              <dd data-testid="request-status"><StatusBadge status={request.status} /></dd>
              {request.ruleName && (
                <>
                  <dt>{t("approvals.request.rule")}</dt>
                  <dd>{request.ruleName}</dd>
                </>
              )}
              {request.submitComment && (
                <>
                  <dt>{t("approvals.request.submitComment")}</dt>
                  <dd>{request.submitComment}</dd>
                </>
              )}
              {request.decisionComment && (
                <>
                  <dt>{t("approvals.request.decisionComment")}</dt>
                  <dd>{request.decisionComment}</dd>
                </>
              )}
            </dl>
          </FormSection>
          {request.steps.length > 0 && (
            <FormSection title={t("approvals.request.steps")}>
              <ol className="ap-steps">
                {request.steps.map((s) => (
                  <li key={s.position}>
                    <strong>{s.stepName}</strong> <span className="muted">({t(`approvals.mode.${s.mode}`)})</span> <StatusBadge status={s.status} />
                    <ul>
                      {s.tasks.map((task) => (
                        <li key={task.id}>
                          {localized(task.nameEn, task.nameAr)} <StatusBadge status={task.status} />
                          {task.decidedByNameEn && task.decidedByNameEn !== task.nameEn && (
                            <span className="muted"> {t("approvals.task.decidedBy", { name: localized(task.decidedByNameEn, task.decidedByNameAr) })}</span>
                          )}
                          {task.comment && <span className="muted"> — {task.comment}</span>}
                        </li>
                      ))}
                    </ul>
                  </li>
                ))}
              </ol>
            </FormSection>
          )}
          <FormSection title={t("approvals.request.history")}>
            <ol className="ap-events">
              {request.events.map((e, i) => (
                <li key={i}>
                  <DateTimeText value={e.at} /> — {t(`approvals.event.${e.kind}`, { position: String(e.stepPosition ?? "") })}
                  {e.actorNameEn && <span> {t("approvals.event.by", { name: localized(e.actorNameEn, e.actorNameAr) })}</span>}
                  {e.onBehalfNameEn && <span> {t("approvals.event.onBehalf", { name: localized(e.onBehalfNameEn, e.onBehalfNameAr) })}</span>}
                  {e.comment && <span className="muted"> — {e.comment}</span>}
                </li>
              ))}
            </ol>
          </FormSection>
        </>
      )}
    </RecordForm>
  );
}
