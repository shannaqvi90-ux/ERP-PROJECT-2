import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { ApiError, api } from "../../../kernel/api";
import { Dialog } from "../../../kernel/dialog";
import { SearchSelect } from "../../../kernel/forms/SearchSelect";
import { useI18n } from "../../../kernel/i18n";
import { SkeletonRows } from "../../../kernel/ui";
import { byteSize } from "../bytes";

/**
 * The platform operator console (p17): a page of its own, served only by the operator console's process on its own port, never by
 * the workspaces' application. The operator signs in with an operator account (not a workspace user) and sees every workspace with
 * its state, plan, modules and use; with the manage permission they create workspaces, change plans and modules, suspend,
 * reactivate and close them, and hand a closing workspace its full export. Keyboard first: "/" filters the list, the arrow keys
 * move through it and Enter opens a workspace, Alt+N starts a new one, Alt+1/2/3 switch between Workspaces, Operator log and
 * Deletions, Alt+L switches the language.
 */

type Operator = { email: string; displayName: string; language: "en" | "ar"; permissions: string[] };
type Limit = { limit: string; max: number | null; used: number };
type Workspace = {
  code: string;
  nameEn: string;
  nameAr: string;
  state: "active" | "suspended" | "closing";
  planKey: string;
  planNameEn: string;
  planNameAr: string;
  source: string;
  modules: string[];
  limits: Limit[];
  closedAt: string | null;
  retentionUntil: string | null;
  deletionDue: boolean;
  licenceValidUntil: string | null;
};
type ModuleRow = { name: string; nameEn: string; nameAr: string; core: boolean; on: boolean; requires: string[] };
type EventRow = { id: string; occurredAt: string; operatorEmail: string; action: string; workspaceCode: string | null; workspaceDeleted: boolean; outcome: string; detail: string | null };
type Deletion = { id: string; deletedAt: string; closedAt: string | null; retentionUntil: string; workspaceSha256: string; tables: number; rows: number; files: number; fileBytes: number; operatorName: string };
type Plan = { key: string; nameEn: string; nameAr: string; modules: string[]; maxUsers: number | null; maxStorageBytes: number | null };

const manage = "operator.console.manage";
type Tab = "workspaces" | "events" | "deletions";

export function OperatorApp() {
  const { t, language, setLanguage } = useI18n();
  const [operator, setOperator] = useState<Operator | null | undefined>(undefined);

  useEffect(() => {
    document.title = t("platform.operator.title");
  }, [t]);

  useEffect(() => {
    api<Operator>("GET", "/api/operator/session")
      .then((signedIn) => {
        setOperator(signedIn);
        setLanguage(signedIn.language);
      })
      .catch(() => setOperator(null));
  }, [setLanguage]);

  useEffect(() => {
    const onKey = (event: globalThis.KeyboardEvent) => {
      if (event.altKey && !event.ctrlKey && !event.metaKey && event.key.toLowerCase() === "l") {
        event.preventDefault();
        setLanguage(language === "ar" ? "en" : "ar");
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [language, setLanguage]);

  if (operator === undefined) return <SkeletonRows label={t("platform.operator.loading")} />;
  if (operator === null) return <OperatorSignIn onSignedIn={(o) => { setOperator(o); setLanguage(o.language); }} />;
  return <OperatorConsole operator={operator} onSignedOut={() => setOperator(null)} />;
}

function LanguageSwitch() {
  const { t, language, setLanguage } = useI18n();
  return (
    <button type="button" className="button" lang={language === "ar" ? "en" : "ar"} onClick={() => setLanguage(language === "ar" ? "en" : "ar")} aria-keyshortcuts="Alt+L">
      {t("platform.operator.otherLanguage")}
    </button>
  );
}

function OperatorSignIn({ onSignedIn }: { onSignedIn: (operator: Operator) => void }) {
  const { t } = useI18n();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      onSignedIn(await api<Operator>("POST", "/api/operator/session", { email, password }));
    } catch (e) {
      setError(e instanceof ApiError ? e.message : t("platform.operator.failed"));
      setPassword("");
    } finally {
      setBusy(false);
    }
  }

  return (
    <main className="signin operator-signin">
      <form className="signin-panel" onSubmit={(e) => void submit(e)} noValidate>
        <div className="signin-header">
          <h1 className="signin-title">{t("platform.operator.signInTitle")}</h1>
          <LanguageSwitch />
        </div>
        <p className="signin-lead">{t("platform.operator.signInLead")}</p>
        <label className="field">
          <span className="field-label">{t("platform.operator.email")}</span>
          <input type="email" dir="ltr" autoComplete="username" autoFocus value={email} onChange={(e) => setEmail(e.target.value)} required />
        </label>
        <label className="field">
          <span className="field-label">{t("platform.operator.password")}</span>
          <input type="password" dir="ltr" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} required />
        </label>
        {error && (
          <p className="field-error" role="alert">
            {error}
          </p>
        )}
        <button type="submit" className="button primary signin-submit" disabled={busy}>
          {t("platform.operator.signIn")}
        </button>
      </form>
    </main>
  );
}

function OperatorConsole({ operator, onSignedOut }: { operator: Operator; onSignedOut: () => void }) {
  const { t } = useI18n();
  const [tab, setTab] = useState<Tab>("workspaces");
  const canManage = operator.permissions.includes(manage);

  useEffect(() => {
    const onKey = (event: globalThis.KeyboardEvent) => {
      if (!event.altKey || event.ctrlKey || event.metaKey) return;
      const next = ({ "1": "workspaces", "2": "events", "3": "deletions" } as Record<string, Tab>)[event.key];
      if (next) {
        event.preventDefault();
        setTab(next);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);

  async function signOut() {
    await api("POST", "/api/operator/session/sign-out").catch(() => undefined);
    onSignedOut();
  }

  return (
    <div className="operator-console">
      <header className="topbar">
        <strong className="brand">{t("platform.operator.title")}</strong>
        <nav className="segmented" aria-label={t("platform.operator.sections")}>
          {(["workspaces", "events", "deletions"] as Tab[]).map((name, index) => (
            <button key={name} type="button" className="segment" aria-pressed={tab === name} aria-keyshortcuts={`Alt+${index + 1}`} onClick={() => setTab(name)}>
              {t(`platform.operator.tab.${name}`)}
            </button>
          ))}
        </nav>
        <div className="topbar-end">
          <span className="user-name">{operator.displayName}</span>
          <span className="muted">{canManage ? t("platform.operator.mayManage") : t("platform.operator.mayRead")}</span>
          <LanguageSwitch />
          <button type="button" className="button" onClick={() => void signOut()}>
            {t("platform.operator.signOut")}
          </button>
        </div>
      </header>
      <main className="operator-main">
        {tab === "workspaces" && <Workspaces canManage={canManage} />}
        {tab === "events" && <EventsPanel />}
        {tab === "deletions" && <DeletionsPanel />}
      </main>
    </div>
  );
}

function useAmounts() {
  const { t, format } = useI18n();
  return useCallback(
    (limit: string, value: number) => {
      if (limit !== "storage") return format.number(value);
      const size = byteSize(value);
      return t(`platform.bytes.${size.unit}`, { size: format.decimal(size.value, size.value.includes(".") ? 1 : 0) });
    },
    [t, format],
  );
}

function stateText(t: (key: string, params?: Record<string, string | number>) => string, w: Workspace) {
  return w.deletionDue ? t("platform.operator.deletionDue") : t(`platform.operator.state.${w.state}`);
}

function Workspaces({ canManage }: { canManage: boolean }) {
  const { t, language, format } = useI18n();
  const amount = useAmounts();
  const [rows, setRows] = useState<Workspace[] | null>(null);
  const [defaultRetention, setDefaultRetention] = useState<number | null>(null);
  const [filter, setFilter] = useState("");
  const [open, setOpen] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);
  const [failed, setFailed] = useState(false);
  const [moduleNames, setModuleNames] = useState<Record<string, { nameEn: string; nameAr: string }>>({});
  const filterRef = useRef<HTMLInputElement>(null);
  useEffect(() => {
    api<{ modules: ModuleRow[] }>("GET", "/api/operator/plans")
      .then((p) => setModuleNames(Object.fromEntries(p.modules.map((m) => [m.name, m]))))
      .catch(() => undefined);
  }, []);
  const tableRef = useRef<HTMLTableSectionElement>(null);

  const load = useCallback(() => {
    api<{ workspaces: Workspace[]; defaultRetentionDays: number | null }>("GET", "/api/operator/workspaces")
      .then((r) => {
        setRows(r.workspaces);
        setDefaultRetention(r.defaultRetentionDays);
        setFailed(false);
      })
      .catch(() => setFailed(true));
  }, []);
  useEffect(load, [load]);

  useEffect(() => {
    const onKey = (event: globalThis.KeyboardEvent) => {
      const typing = event.target instanceof HTMLElement && /^(INPUT|SELECT|TEXTAREA)$/.test(event.target.tagName);
      if (event.key === "/" && !typing) {
        event.preventDefault();
        filterRef.current?.focus();
      } else if (event.altKey && !event.ctrlKey && event.key.toLowerCase() === "n" && canManage) {
        event.preventDefault();
        setCreating(true);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [canManage]);

  const shown = useMemo(() => {
    const words = filter.trim().toLowerCase().split(/\s+/).filter(Boolean);
    return (rows ?? []).filter((w) => {
      const text = `${w.code} ${w.nameEn} ${w.nameAr} ${w.planNameEn} ${w.planNameAr} ${t(`platform.operator.state.${w.state}`)}`.toLowerCase();
      return words.every((word) => text.includes(word));
    });
  }, [rows, filter, t]);

  function onRowKey(event: KeyboardEvent<HTMLButtonElement>, code: string) {
    const rowsInTable = Array.from(tableRef.current?.querySelectorAll<HTMLButtonElement>("button[data-workspace]") ?? []);
    const index = rowsInTable.indexOf(event.currentTarget);
    if (event.key === "ArrowDown") {
      event.preventDefault();
      rowsInTable[Math.min(index + 1, rowsInTable.length - 1)]?.focus();
    } else if (event.key === "ArrowUp") {
      event.preventDefault();
      rowsInTable[Math.max(index - 1, 0)]?.focus();
    } else if (event.key === "Enter") {
      event.preventDefault();
      setOpen(code);
    }
  }

  if (failed) return <p role="alert">{t("platform.operator.failed")}</p>;
  if (!rows) return <SkeletonRows label={t("platform.operator.loading")} />;
  const name = (w: Workspace) => (language === "ar" ? w.nameAr : w.nameEn);
  const plan = (w: Workspace) => (w.source === "licence" ? t("platform.plan.fromLicence") : language === "ar" ? w.planNameAr : w.planNameEn);
  const use = (w: Workspace, limit: string) => {
    const l = w.limits.find((x) => x.limit === limit);
    if (!l) return "";
    return l.max === null ? t("platform.operator.useNoLimit", { used: amount(limit, l.used) }) : t("platform.operator.useOf", { used: amount(limit, l.used), max: amount(limit, l.max) });
  };

  return (
    <section aria-labelledby="operator-workspaces">
      <div className="screen-header">
        <h1 id="operator-workspaces">{t("platform.operator.tab.workspaces")}</h1>
        <input
          ref={filterRef}
          type="search"
          className="search"
          aria-label={t("platform.operator.filter")}
          placeholder={t("platform.operator.filterHint")}
          aria-keyshortcuts="/"
          value={filter}
          onChange={(e) => setFilter(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === "ArrowDown") {
              e.preventDefault();
              tableRef.current?.querySelector<HTMLButtonElement>("button[data-workspace]")?.focus();
            }
          }}
        />
        {canManage && (
          <button type="button" className="button primary" aria-keyshortcuts="Alt+N" onClick={() => setCreating(true)}>
            {t("platform.operator.new")}
          </button>
        )}
      </div>
      <p className="muted" aria-live="polite">
        {t("platform.operator.count", { count: shown.length, total: rows.length })}
      </p>
      <table className="grid operator-workspaces">
        <thead>
          <tr>
            <th scope="col">{t("platform.operator.code")}</th>
            <th scope="col">{t("platform.operator.name")}</th>
            <th scope="col">{t("platform.operator.stateColumn")}</th>
            <th scope="col">{t("platform.plan.name")}</th>
            <th scope="col">{t("platform.modules.title")}</th>
            <th scope="col">{t("platform.limit.users")}</th>
            <th scope="col">{t("platform.limit.storage")}</th>
            <th scope="col">{t("platform.plan.retentionUntil")}</th>
          </tr>
        </thead>
        <tbody ref={tableRef}>
          {shown.map((w) => (
            <tr key={w.code} aria-selected={open === w.code}>
              <td dir="ltr">
                <button type="button" className="link-button" data-workspace={w.code} onClick={() => setOpen(w.code)} onKeyDown={(e) => onRowKey(e, w.code)}>
                  {w.code}
                </button>
              </td>
              <td>{name(w)}</td>
              <td>{stateText(t, w)}</td>
              <td>{plan(w)}</td>
              <td>
                {w.modules.length === 0
                  ? t("platform.operator.coreOnly")
                  : w.modules.map((m) => (moduleNames[m] ? (language === "ar" ? moduleNames[m].nameAr : moduleNames[m].nameEn) : m)).join(language === "ar" ? "، " : ", ")}
              </td>
              <td>{use(w, "users")}</td>
              <td>{use(w, "storage")}</td>
              <td>{w.retentionUntil ? format.date(w.retentionUntil) : ""}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {open && (
        <WorkspacePanel
          key={open}
          code={open}
          canManage={canManage}
          defaultRetention={defaultRetention}
          onClose={() => setOpen(null)}
          onChanged={load}
        />
      )}
      {creating && (
        <NewWorkspaceDialog
          onClose={() => setCreating(false)}
          onCreated={() => {
            load();
          }}
        />
      )}
    </section>
  );
}

function WorkspacePanel({ code, canManage, defaultRetention, onClose, onChanged }: { code: string; canManage: boolean; defaultRetention: number | null; onClose: () => void; onChanged: () => void }) {
  const { t, language, format, formatDateTime } = useI18n();
  const amount = useAmounts();
  const [detail, setDetail] = useState<{ workspace: Workspace; modules: ModuleRow[]; events: EventRow[] } | null>(null);
  const [plans, setPlans] = useState<Plan[]>([]);
  const [planKey, setPlanKey] = useState("");
  const [days, setDays] = useState(defaultRetention?.toString() ?? "");
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null);
  const [busy, setBusy] = useState(false);
  const [confirm, setConfirm] = useState<"suspend" | "close" | null>(null);

  const load = useCallback(() => {
    api<{ workspace: Workspace; modules: ModuleRow[]; events: EventRow[] }>("GET", `/api/operator/workspaces/${encodeURIComponent(code)}`)
      .then((d) => {
        setDetail(d);
        setPlanKey(d.workspace.planKey);
      })
      .catch(() => setMessage({ text: t("platform.operator.failed"), error: true }));
  }, [code]);
  useEffect(load, [load]);
  useEffect(() => {
    api<{ plans: Plan[] }>("GET", "/api/operator/plans")
      .then((p) => setPlans(p.plans))
      .catch(() => undefined);
  }, []);

  async function act(path: string, body: unknown, done: string) {
    setBusy(true);
    setMessage(null);
    try {
      await api("POST", `/api/operator/workspaces/${encodeURIComponent(code)}/${path}`, body);
      setMessage({ text: done, error: false });
      load();
      onChanged();
    } catch (e) {
      setMessage({ text: e instanceof ApiError ? e.message : t("platform.operator.failed"), error: true });
    } finally {
      setBusy(false);
      setConfirm(null);
    }
  }

  async function exportAll(format: "csv" | "json") {
    setBusy(true);
    setMessage(null);
    try {
      const response = await fetch(`/api/operator/workspaces/${encodeURIComponent(code)}/export`, {
        method: "POST",
        credentials: "same-origin",
        headers: { "Content-Type": "application/json", "X-Erp-Request": "1", "Accept-Language": language },
        body: JSON.stringify({ format }),
      });
      if (!response.ok) {
        const problem = (await response.json().catch(() => ({}))) as { title?: string };
        setMessage({ text: problem.title ?? t("platform.operator.failed"), error: true });
        return;
      }
      const blob = await response.blob();
      const link = document.createElement("a");
      link.href = URL.createObjectURL(blob);
      link.download = `${code}-full-export.zip`;
      link.click();
      URL.revokeObjectURL(link.href);
      setMessage({ text: t("platform.operator.exported"), error: false });
      load();
    } finally {
      setBusy(false);
    }
  }

  const w = detail?.workspace;
  const name = (m: { nameEn: string; nameAr: string }) => (language === "ar" ? m.nameAr : m.nameEn);
  return (
    <Dialog title={w ? t("platform.operator.workspaceTitle", { name: name(w), code }) : code} onClose={onClose} className="operator-panel">
      {!detail || !w ? (
        <SkeletonRows label={t("platform.operator.loading")} />
      ) : (
        <>
          <dl className="facts">
            <dt>{t("platform.operator.stateColumn")}</dt>
            <dd>{stateText(t, w)}</dd>
            <dt>{t("platform.plan.name")}</dt>
            <dd>{w.source === "licence" ? t("platform.plan.fromLicence") : name({ nameEn: w.planNameEn, nameAr: w.planNameAr })}</dd>
            {w.limits.map((l) => (
              <FactPair
                key={l.limit}
                term={t(`platform.limit.${l.limit}`)}
                value={l.max === null ? t("platform.operator.useNoLimit", { used: amount(l.limit, l.used) }) : t("platform.operator.useOf", { used: amount(l.limit, l.used), max: amount(l.limit, l.max) })}
              />
            ))}
            {w.closedAt && <FactPair term={t("platform.operator.closedAt")} value={format.date(w.closedAt)} />}
            {w.retentionUntil && <FactPair term={t("platform.plan.retentionUntil")} value={format.date(w.retentionUntil)} />}
            {w.licenceValidUntil && <FactPair term={t("platform.licence.validUntil")} value={format.date(w.licenceValidUntil)} />}
          </dl>
          {w.deletionDue && <p className="notice">{t("platform.operator.deletionDueNote", { code })}</p>}

          {message && (
            <p className={message.error ? "field-error" : "notice"} role={message.error ? "alert" : "status"}>
              {message.text}
            </p>
          )}

          <table className="grid">
            <caption>{t("platform.modules.title")}</caption>
            <thead>
              <tr>
                <th scope="col">{t("platform.modules.module")}</th>
                <th scope="col">{t("platform.modules.state")}</th>
                {canManage && <th scope="col">{t("platform.operator.change")}</th>}
              </tr>
            </thead>
            <tbody>
              {detail.modules
                .filter((m) => !m.core)
                .map((m) => (
                  <tr key={m.name}>
                    <td>{name(m)}</td>
                    <td>{m.on ? t("platform.modules.on") : t("platform.modules.off")}</td>
                    {canManage && (
                      <td>
                        <button
                          type="button"
                          className="button"
                          disabled={busy || w.source === "licence"}
                          onClick={() => void act("modules", { module: m.name, on: !m.on }, m.on ? t("platform.operator.moduleTurnedOff", { module: name(m) }) : t("platform.operator.moduleTurnedOn", { module: name(m) }))}
                        >
                          {m.on ? t("platform.operator.turnOff", { module: name(m) }) : t("platform.operator.turnOn", { module: name(m) })}
                        </button>
                      </td>
                    )}
                  </tr>
                ))}
              <tr>
                <td>{t("platform.operator.coreModules")}</td>
                <td>{t("platform.modules.core")}</td>
                {canManage && <td />}
              </tr>
            </tbody>
          </table>

          {canManage && (
            <div className="operator-actions">
              <form
                className="operator-action"
                onSubmit={(e) => {
                  e.preventDefault();
                  void act("plan", { plan: planKey }, t("platform.operator.planChanged"));
                }}
              >
                <label className="field">
                  <span className="field-label">{t("platform.operator.changePlan")}</span>
                  <SearchSelect
                    id="operator-change-plan"
                    name="plan"
                    value={planKey}
                    options={plans.map((p) => ({ value: p.key, label: name(p) }))}
                    disabled={w.source === "licence"}
                    onChange={setPlanKey}
                  />
                </label>
                <button type="submit" className="button" disabled={busy || w.source === "licence" || planKey === w.planKey}>
                  {t("platform.operator.apply")}
                </button>
              </form>
              <div className="operator-action">
                {w.state === "active" && (
                  <button type="button" className="button" disabled={busy} onClick={() => setConfirm("suspend")}>
                    {t("platform.operator.suspend")}
                  </button>
                )}
                {w.state !== "active" && (
                  <button type="button" className="button" disabled={busy} onClick={() => void act("reactivate", {}, t("platform.operator.reactivated"))}>
                    {t("platform.operator.reactivate")}
                  </button>
                )}
                {w.state !== "closing" && (
                  <button type="button" className="button" disabled={busy} onClick={() => setConfirm("close")}>
                    {t("platform.operator.close")}
                  </button>
                )}
              </div>
              {w.state === "closing" && (
                <div className="operator-action">
                  <span className="field-label">{t("platform.operator.exportLead")}</span>
                  <button type="button" className="button primary" disabled={busy} onClick={() => void exportAll("csv")}>
                    {t("platform.operator.exportCsv")}
                  </button>
                  <button type="button" className="button" disabled={busy} onClick={() => void exportAll("json")}>
                    {t("platform.operator.exportJson")}
                  </button>
                </div>
              )}
            </div>
          )}

          {confirm === "suspend" && (
            <div className="operator-confirm" role="group" aria-label={t("platform.operator.suspend")}>
              <p>{t("platform.operator.suspendConfirm", { code })}</p>
              <button type="button" className="button primary" autoFocus disabled={busy} onClick={() => void act("suspend", {}, t("platform.operator.suspended"))}>
                {t("platform.operator.suspend")}
              </button>
              <button type="button" className="button" onClick={() => setConfirm(null)}>
                {t("platform.operator.cancel")}
              </button>
            </div>
          )}
          {confirm === "close" && (
            <form
              className="operator-confirm"
              aria-label={t("platform.operator.close")}
              onSubmit={(e) => {
                e.preventDefault();
                void act("close", { retentionDays: days.trim() === "" ? null : Number(days) }, t("platform.operator.closed"));
              }}
            >
              <p>{t("platform.operator.closeConfirm", { code })}</p>
              <label className="field">
                <span className="field-label">{t("platform.operator.retentionDays")}</span>
                <input type="number" inputMode="numeric" min={1} max={3650} autoFocus value={days} onChange={(e) => setDays(e.target.value)} />
              </label>
              <p className="muted">{defaultRetention === null ? t("platform.operator.retentionNoDefault") : t("platform.operator.retentionDefault", { count: defaultRetention })}</p>
              <button type="submit" className="button primary" disabled={busy}>
                {t("platform.operator.close")}
              </button>
              <button type="button" className="button" onClick={() => setConfirm(null)}>
                {t("platform.operator.cancel")}
              </button>
            </form>
          )}

          <table className="grid">
            <caption>{t("platform.operator.tab.events")}</caption>
            <thead>
              <tr>
                <th scope="col">{t("platform.operator.when")}</th>
                <th scope="col">{t("platform.operator.who")}</th>
                <th scope="col">{t("platform.operator.what")}</th>
                <th scope="col">{t("platform.operator.outcome")}</th>
              </tr>
            </thead>
            <tbody>
              {detail.events.map((e) => (
                <tr key={e.id}>
                  <td>{formatDateTime(e.occurredAt)}</td>
                  <td dir="ltr">{e.operatorEmail}</td>
                  <td>{t(`platform.operator.action.${e.action}`)}</td>
                  <td>{t(`platform.operator.outcome.${e.outcome}`)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <div className="dialog-actions">
            <button type="button" className="button" onClick={onClose}>
              {t("platform.operator.closePanel")}
            </button>
          </div>
        </>
      )}
    </Dialog>
  );
}

function FactPair({ term, value }: { term: string; value: string }) {
  return (
    <>
      <dt>{term}</dt>
      <dd>{value}</dd>
    </>
  );
}

function NewWorkspaceDialog({ onClose, onCreated }: { onClose: () => void; onCreated: () => void }) {
  const { t, language } = useI18n();
  const [form, setForm] = useState({ code: "", nameEn: "", nameAr: "", adminEmail: "", adminName: "", language: "en", plan: "starter" });
  const [plans, setPlans] = useState<Plan[]>([]);
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [error, setError] = useState<string | null>(null);
  const [created, setCreated] = useState<{ code: string; adminEmail: string; initialPassword: string } | null>(null);
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    api<{ plans: Plan[] }>("GET", "/api/operator/plans")
      .then((p) => setPlans(p.plans))
      .catch(() => undefined);
  }, []);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setErrors({});
    setError(null);
    try {
      setCreated(await api<{ code: string; adminEmail: string; initialPassword: string }>("POST", "/api/operator/workspaces", form));
      onCreated();
    } catch (e) {
      if (e instanceof ApiError) {
        setError(e.message);
        setErrors(Object.fromEntries(Object.entries(e.fieldErrors).map(([k, v]) => [k, v[0]?.message ?? e.message])));
      } else {
        setError(t("platform.operator.failed"));
      }
    } finally {
      setBusy(false);
    }
  }

  const field = (key: keyof typeof form, label: string, props: { dir?: "ltr" | "rtl"; type?: string; autoFocus?: boolean } = {}) => (
    <label className="field">
      <span className="field-label">{label}</span>
      <input
        type={props.type ?? "text"}
        dir={props.dir}
        autoFocus={props.autoFocus}
        value={form[key]}
        aria-invalid={errors[key] ? true : undefined}
        onChange={(e) => setForm({ ...form, [key]: e.target.value })}
      />
      {errors[key] && <span className="field-error">{errors[key]}</span>}
    </label>
  );

  return (
    <Dialog title={t("platform.operator.new")} onClose={onClose}>
      {created ? (
        <div role="status">
          <p>{t("platform.operator.createdLead", { code: created.code })}</p>
          <dl className="facts">
            <dt>{t("platform.operator.adminEmail")}</dt>
            <dd dir="ltr">{created.adminEmail}</dd>
            <dt>{t("platform.operator.initialPassword")}</dt>
            <dd dir="ltr">
              <code>{created.initialPassword}</code>
            </dd>
          </dl>
          <p className="muted">{t("platform.operator.initialPasswordNote")}</p>
          <div className="dialog-actions">
            <button type="button" className="button primary" autoFocus onClick={onClose}>
              {t("platform.operator.done")}
            </button>
          </div>
        </div>
      ) : (
        <form onSubmit={(e) => void submit(e)} noValidate>
          {field("code", t("platform.operator.code"), { dir: "ltr", autoFocus: true })}
          {field("nameEn", t("platform.operator.nameEn"), { dir: "ltr" })}
          {field("nameAr", t("platform.operator.nameAr"), { dir: "rtl" })}
          {field("adminEmail", t("platform.operator.adminEmail"), { dir: "ltr", type: "email" })}
          {field("adminName", t("platform.operator.adminName"))}
          <label className="field">
            <span className="field-label">{t("platform.operator.language")}</span>
            <SearchSelect
              id="operator-new-language"
              name="language"
              value={form.language}
              options={[
                { value: "en", label: t("platform.operator.languageEn") },
                { value: "ar", label: t("platform.operator.languageAr") },
              ]}
              onChange={(language) => setForm({ ...form, language })}
            />
          </label>
          <label className="field">
            <span className="field-label">{t("platform.plan.name")}</span>
            <SearchSelect
              id="operator-new-plan"
              name="plan"
              value={form.plan}
              options={plans.map((p) => ({ value: p.key, label: language === "ar" ? p.nameAr : p.nameEn }))}
              onChange={(plan) => setForm({ ...form, plan })}
            />
          </label>
          {error && (
            <p className="field-error" role="alert">
              {error}
            </p>
          )}
          <div className="dialog-actions">
            <button type="submit" className="button primary" disabled={busy}>
              {t("platform.operator.create")}
            </button>
            <button type="button" className="button" onClick={onClose}>
              {t("platform.operator.cancel")}
            </button>
          </div>
        </form>
      )}
    </Dialog>
  );
}

function EventsPanel() {
  const { t, formatDateTime } = useI18n();
  const [events, setEvents] = useState<EventRow[] | null>(null);
  useEffect(() => {
    api<{ events: EventRow[] }>("GET", "/api/operator/events")
      .then((r) => setEvents(r.events))
      .catch(() => setEvents([]));
  }, []);
  if (!events) return <SkeletonRows label={t("platform.operator.loading")} />;
  return (
    <section>
      <div className="screen-header">
        <h1>{t("platform.operator.tab.events")}</h1>
      </div>
      <table className="grid">
        <thead>
          <tr>
            <th scope="col">{t("platform.operator.when")}</th>
            <th scope="col">{t("platform.operator.who")}</th>
            <th scope="col">{t("platform.operator.what")}</th>
            <th scope="col">{t("platform.operator.code")}</th>
            <th scope="col">{t("platform.operator.outcome")}</th>
            <th scope="col">{t("platform.operator.detail")}</th>
          </tr>
        </thead>
        <tbody>
          {events.map((e) => (
            <tr key={e.id}>
              <td>{formatDateTime(e.occurredAt)}</td>
              <td dir="ltr">{e.operatorEmail}</td>
              <td>{t(`platform.operator.action.${e.action}`)}</td>
              <td dir="ltr">{e.workspaceDeleted ? t("platform.operator.deletedWorkspace") : (e.workspaceCode ?? "")}</td>
              <td>{t(`platform.operator.outcome.${e.outcome}`)}</td>
              <td dir="ltr">{e.detail ?? ""}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  );
}

function DeletionsPanel() {
  const { t, format, formatDateTime } = useI18n();
  const amount = useAmounts();
  const [rows, setRows] = useState<Deletion[] | null>(null);
  useEffect(() => {
    api<{ deletions: Deletion[] }>("GET", "/api/operator/deletions")
      .then((r) => setRows(r.deletions))
      .catch(() => setRows([]));
  }, []);
  if (!rows) return <SkeletonRows label={t("platform.operator.loading")} />;
  return (
    <section>
      <div className="screen-header">
        <h1>{t("platform.operator.tab.deletions")}</h1>
      </div>
      <p className="muted">{t("platform.operator.deletionsLead")}</p>
      {rows.length === 0 ? (
        <p className="empty-state">{t("platform.operator.noDeletions")}</p>
      ) : (
        <table className="grid">
          <thead>
            <tr>
              <th scope="col">{t("platform.operator.deletedAt")}</th>
              <th scope="col">{t("platform.plan.retentionUntil")}</th>
              <th scope="col">{t("platform.operator.rows")}</th>
              <th scope="col">{t("platform.operator.files")}</th>
              <th scope="col">{t("platform.operator.who")}</th>
              <th scope="col">{t("platform.operator.workspaceHash")}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((d) => (
              <tr key={d.id}>
                <td>{formatDateTime(d.deletedAt)}</td>
                <td>{format.date(d.retentionUntil)}</td>
                <td>{t("platform.operator.rowsInTables", { rows: format.number(d.rows), tables: format.number(d.tables) })}</td>
                <td>{t("platform.operator.filesOfSize", { files: format.number(d.files), size: amount("storage", d.fileBytes) })}</td>
                <td dir="ltr">{d.operatorName}</td>
                <td dir="ltr">
                  <code>{d.workspaceSha256.slice(0, 16)}</code>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}
