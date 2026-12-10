import { useCallback, useEffect, useRef, useState } from "react";
import { api } from "../../kernel/api";
import { useI18n } from "../../kernel/i18n";
import { recordInAddress, recordPath, replaceAddress } from "../../kernel/router";
import { AmountText, DateTimeText, RequestPanel, RequestsScreen, useLocalized } from "./RequestsPage";
import { approvalsChanged, type RequestRow } from "./types";

type Page = { items: RequestRow[]; total: number };

/** Every approval request of the workspace. */
export function RequestsPage() {
  return <RequestsScreen />;
}

/**
 * Waiting for my approval: the requests that wait for the caller (or for someone they stand in for), the longest waiting first, each
 * a button; opening one (a click, or Enter) shows the request beside the list with its decision ready (Approve, Alt+V; Reject with a reason,
 * Alt+X). It is the caller's own work, read through its own endpoint, never the workspace's list.
 */
export function InboxPage() {
  const { t, format } = useI18n();
  const localized = useLocalized();
  const [page, setPage] = useState<Page | null>(null);
  const [search, setSearch] = useState("");
  const [problem, setProblem] = useState<string | null>(null);
  const [reload, setReload] = useState(0);
  const [openId, setOpenId] = useState<string | null>(() => recordInAddress());
  const list = useRef<HTMLTableElement>(null);

  useEffect(() => {
    const controller = new AbortController();
    const timer = window.setTimeout(() => {
      const params = new URLSearchParams({ take: "100" });
      if (search.trim()) params.set("search", search.trim());
      api<Page>("GET", `/api/approvals/inbox?${params}`, undefined, { signal: controller.signal }).then(
        (answer) => {
          setPage(answer);
          setProblem(null);
        },
        (e) => {
          if (!controller.signal.aborted) setProblem(e instanceof Error ? e.message : String(e));
        },
      );
    }, search ? 200 : 0);
    return () => {
      controller.abort();
      window.clearTimeout(timer);
    };
  }, [search, reload]);

  useEffect(() => {
    const again = () => setReload((n) => n + 1);
    window.addEventListener(approvalsChanged, again);
    return () => window.removeEventListener(approvalsChanged, again);
  }, []);

  const open = useCallback((id: string | null) => {
    setOpenId(id);
    replaceAddress(recordPath("/approvals/inbox", id));
  }, []);

  const move = (event: React.KeyboardEvent) => {
    if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
    const buttons = [...(list.current?.querySelectorAll<HTMLButtonElement>("button.ap-inbox-item") ?? [])];
    const at = buttons.indexOf(document.activeElement as HTMLButtonElement);
    if (at < 0) return;
    event.preventDefault();
    buttons[Math.max(0, Math.min(buttons.length - 1, at + (event.key === "ArrowDown" ? 1 : -1)))]?.focus();
  };

  return (
    <div className={`ap-list ap-inbox${openId ? " has-record" : ""}`}>
      <section className="ap-inbox-list" aria-labelledby="ap-inbox-title">
        <h1 id="ap-inbox-title">{t("approvals.inbox.title")}</h1>
        <p className="muted" aria-live="polite">{page ? t("approvals.inbox.count", { count: page.total }) : t("approvals.inbox.loading")}</p>
        <input type="search" className="search" value={search} onChange={(e) => setSearch(e.target.value)} placeholder={t("approvals.inbox.search")} aria-label={t("approvals.inbox.search")} autoFocus={!openId} />
        {problem && (
          <div className="alert" role="alert">
            {problem}
          </div>
        )}
        {page && page.items.length === 0 && <p className="muted">{t("approvals.inbox.empty")}</p>}
        <table ref={list} role="grid" className="ap-inbox-items" aria-label={t("approvals.inbox.title")} aria-rowcount={page ? page.items.length + 1 : undefined} onKeyDown={move}>
          <thead>
            <tr>
              <th scope="col">{t("approvals.request.record")}</th>
              <th scope="col">{t("approvals.request.amount")}</th>
              <th scope="col">{t("approvals.request.submittedBy")}</th>
              <th scope="col">{t("approvals.request.submittedAt")}</th>
            </tr>
          </thead>
          <tbody>
            {page?.items.map((r) => (
              <tr key={r.id} aria-selected={r.id === openId}>
                <td>
                  <button type="button" className="ap-inbox-item" aria-current={r.id === openId} onClick={() => open(r.id)} data-testid="inbox-item">
                    <strong>{localized(r.recordTitleEn, r.recordTitleAr)}</strong> <span className="muted">{localized(r.typeNameEn, r.typeNameAr)}</span>
                  </button>
                </td>
                <td><AmountText amount={r.requestAmount} currency={r.requestCurrency} /></td>
                <td>{localized(r.submittedByEn, r.submittedByAr)}</td>
                <td><DateTimeText value={r.submittedAt} /></td>
              </tr>
            ))}
          </tbody>
        </table>
        {page && page.total > page.items.length && <p className="muted">{t("approvals.inbox.more", { shown: format.number(page.items.length), total: format.number(page.total) })}</p>}
      </section>
      {openId && (
        <div className="list-record">
          <RequestPanel key={openId} id={openId} inbox onChanged={() => setReload((n) => n + 1)} onClose={() => open(null)} />
        </div>
      )}
    </div>
  );
}
