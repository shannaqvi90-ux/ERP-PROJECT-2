import { useCallback, useEffect, useId, useRef, useState, type ChangeEvent, type DragEvent } from "react";
import { api, ApiError, sessionEndedEvent } from "../../kernel/api";
import { Dialog } from "../../kernel/dialog";
import { SearchSelect } from "../../kernel/forms/SearchSelect";
import { requestLanguage, useI18n } from "../../kernel/i18n";
import "./importexport.css";
import { importBase, type ImportFields, type ImportSession } from "./types";

/** How often a file that runs in the background is looked at again. */
const pollMilliseconds = 1200;

/** Uploads the file's bytes (the name goes in a header) and answers the session, or the problem the server gave. */
async function upload(table: string, file: File): Promise<ImportSession> {
  const response = await fetch(`${importBase(table)}/imports`, {
    method: "POST",
    headers: { "X-Erp-Request": "1", "X-File-Name": encodeURIComponent(file.name), "Content-Type": "application/octet-stream", Accept: "application/json", "Accept-Language": requestLanguage() },
    credentials: "same-origin",
    body: file,
  });
  const text = await response.text();
  if (response.ok) return JSON.parse(text) as ImportSession;
  if (response.status === 401) window.dispatchEvent(new Event(sessionEndedEvent));
  let body: Record<string, unknown> = {};
  try {
    body = JSON.parse(text) as Record<string, unknown>;
  } catch {
    // Not a problem document: the status says it.
  }
  const errors = body.errors as Record<string, { message: string }[]> | undefined;
  throw new ApiError(response.status, { ...body, title: errors?.file?.[0]?.message ?? (body.title as string | undefined) ?? `HTTP ${response.status}` });
}

/**
 * Imports a CSV or XLSX file into a kind of record (p14): choose the file (it is read at once and its columns are matched to the
 * record's fields by name and by what earlier imports chose), look at the preview and change any column's field, check the file
 * (nothing is written) or import it, read the report and take the error file. Small files are done when the answer comes; large ones run
 * in the background and the dialog looks at them until they end. The result of a check or a run is shown first, at the top of the
 * dialog, where it is seen without scrolling (the mapping folds away under it), and is announced; with problems the focus goes to the
 * result, so Enter cannot import past a report nobody saw. Keyboard first: the file button has the focus on opening, Enter imports,
 * Escape closes.
 */
export function ImportDialog({ table, titleKey, onClose, onDone }: { table: string; titleKey: string; onClose: () => void; onDone: () => void }) {
  const { t, format } = useI18n();
  const [fields, setFields] = useState<ImportFields | null>(null);
  const [session, setSession] = useState<ImportSession | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [skip, setSkip] = useState(false);
  const [onDuplicate, setOnDuplicate] = useState<"create" | "skip" | "update">("create");
  const [dragging, setDragging] = useState(false);
  const input = useRef<HTMLInputElement>(null);
  const runButton = useRef<HTMLButtonElement>(null);
  const closeButton = useRef<HTMLButtonElement>(null);
  const report = useRef<HTMLElement>(null);
  const ids = useId();
  // The mapping is open until a check or a run has a result to show; then it folds under the result (open again with one key).
  const [mapOpen, setMapOpen] = useState(true);
  const done = useRef(onDone);
  done.current = onDone;
  const imported = useRef(false);

  const generalProblem = useRef(t("importexport.problem"));
  generalProblem.current = t("importexport.problem");
  useEffect(() => {
    let cancelled = false;
    api<ImportFields>("GET", `${importBase(table)}/fields`)
      .then((f) => !cancelled && setFields(f))
      .catch((e: unknown) => !cancelled && setProblem(e instanceof ApiError ? e.message : generalProblem.current));
    return () => {
      cancelled = true;
    };
  }, [table]);

  // The records the import wrote are on the list behind the dialog: it reads them again once, when the dialog closes.
  const finish = useCallback(() => {
    if (imported.current) done.current();
    onClose();
  }, [onClose]);

  const sessionId = session?.id;
  const running = session?.status === "running";
  useEffect(() => {
    if (!sessionId || !running) return;
    const timer = window.setInterval(() => {
      api<ImportSession>("GET", `${importBase(table)}/imports/${sessionId}`)
        .then((s) => {
          setSession(s);
          if (s.status === "completed") imported.current = true;
        })
        .catch(() => undefined);
    }, pollMilliseconds);
    return () => window.clearInterval(timer);
  }, [sessionId, running, table]);

  async function choose(file: File | undefined) {
    if (!file || busy) return;
    setProblem(null);
    setBusy(true);
    try {
      setSession(await upload(table, file));
    } catch (e) {
      setProblem(e instanceof ApiError ? e.message : t("importexport.problem"));
    } finally {
      setBusy(false);
    }
  }

  async function setField(index: number, field: string) {
    if (!session) return;
    setProblem(null);
    try {
      setSession(await api<ImportSession>("PUT", `${importBase(table)}/imports/${session.id}/mapping`, { columns: [{ index, field: field || null }] }));
    } catch (e) {
      setProblem(e instanceof ApiError ? e.message : t("importexport.problem"));
    }
  }

  async function run(dryRun: boolean) {
    if (!session || busy) return;
    setProblem(null);
    setBusy(true);
    try {
      const next = await api<ImportSession>("POST", `${importBase(table)}/imports/${session.id}/run`, { dryRun, onError: skip ? "skip" : "reject", onDuplicate });
      setSession(next);
      if (next.status === "completed") imported.current = true;
    } catch (e) {
      setProblem(e instanceof ApiError ? e.message : t("importexport.problem"));
    } finally {
      setBusy(false);
    }
  }

  function again() {
    setSession(null);
    setProblem(null);
    window.setTimeout(() => input.current?.focus(), 0);
  }

  const mapped = session?.status === "uploaded" || session?.status === "checked" || session?.status === "failed";
  const finished = session?.status === "completed";
  const ready = mapped && session.missingFields.length === 0;
  const failedRun = session?.status === "failed";
  // The result of the last check or run: shown at the top, announced, and the reason the mapping folds away.
  const hasReport = !!session && (session.status === "checked" || finished || (failedRun && !!session.failure) || session.issues.length > 0);
  const problems = !!session && (failedRun || session.rowsFailed > 0);

  // What the result says, in one line, for the live region (it is read out once, whatever has the focus).
  let announcement = "";
  if (session && hasReport) {
    const parts: string[] = [];
    if (session.status === "checked")
      parts.push(
        t("importexport.import.checked", {
          valid: t("importexport.import.validRows", { count: session.rowsValid }),
          failed: t("importexport.import.failedRows", { count: session.rowsFailed }),
        }),
      );
    if (finished) {
      parts.push(t("importexport.import.done", { count: session.rowsImported }));
      if (session.rowsFailed > 0) parts.push(t("importexport.import.someFailed", { count: session.rowsFailed }));
    }
    if (failedRun && session.failure) parts.push(session.failure);
    if (session.issues.length > 0 && !finished) parts.push(t("importexport.report.next"));
    announcement = parts.join(" ");
  }

  // The keyboard follows the dialog's steps: the file chosen, focus goes to Import; a check with nothing wrong, to Import; a result with
  // problems, to the result itself (shown at the top, its first link the error file); the run ended, to Close. A control that disappears
  // or is disabled must not leave the focus on the page behind, where Escape would not reach the dialog.
  const step = session ? `${session.id}:${session.status}:${session.rowsFailed}` : "";
  useEffect(() => {
    if (!step) return;
    const [, status, failedRows] = step.split(":");
    const withReport = status === "checked" || status === "failed" || status === "completed";
    setMapOpen(!withReport);
    const timer = window.setTimeout(() => {
      if (withReport) report.current?.scrollIntoView?.({ block: "start" });
      if (status === "completed") closeButton.current?.focus();
      else if (withReport && (status === "failed" || Number(failedRows) > 0)) (report.current ?? closeButton.current)?.focus();
      else if (status === "checked" || status === "uploaded") (runButton.current && !runButton.current.disabled ? runButton.current : closeButton.current)?.focus();
    }, 0);
    return () => window.clearTimeout(timer);
  }, [step]);

  const fieldChoices = (fields?.items ?? []).map((f) => ({ value: f.key, label: f.required ? `${f.label} *` : f.label }));
  const duplicateChoices = [
    { value: "create", label: t("importexport.import.duplicate.create") },
    { value: "skip", label: t("importexport.import.duplicate.skip") },
    ...(fields?.canUpdate ? [{ value: "update", label: t("importexport.import.duplicate.update") }] : []),
  ];

  return (
    <Dialog title={t("importexport.import.title", { kind: t(titleKey) })} onClose={finish} className="ie-dialog" initialFocus={input}>
      <div className="ie-body">
        {!session && (
          <div
            className={dragging ? "ie-drop ie-dragging" : "ie-drop"}
            onDragOver={(e: DragEvent) => {
              e.preventDefault();
              setDragging(true);
            }}
            onDragLeave={() => setDragging(false)}
            onDrop={(e: DragEvent) => {
              e.preventDefault();
              setDragging(false);
              void choose(e.dataTransfer.files[0]);
            }}
          >
            <p>{t("importexport.import.intro")}</p>
            <input
              ref={input}
              type="file"
              className="ie-file"
              accept=".csv,.xlsx,text/csv,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
              aria-label={t("importexport.import.choose")}
              data-testid="import-file"
              disabled={busy}
              onChange={(e: ChangeEvent<HTMLInputElement>) => void choose(e.target.files?.[0])}
            />
            {fields && (
              <p className="ie-hint">
                {t("importexport.import.limits", { rows: format.number(fields.maxRows), megabytes: format.number(Math.floor(fields.maxFileBytes / (1024 * 1024))) })}{" "}
                <a href={`${importBase(table)}/template`} download>
                  {t("importexport.import.template")}
                </a>
              </p>
            )}
          </div>
        )}

        {problem && (
          <p className="notice error" role="alert" data-testid="import-problem">
            {problem}
          </p>
        )}

        {session && (
          <>
            <p className="ie-file-line">
              <strong dir="auto">{session.fileName}</strong> · {t("importexport.import.rows", { count: session.rowCount })}
              {mapped && (
                <>
                  {" "}
                  <button type="button" className="button ghost" onClick={again}>
                    {t("importexport.import.another")}
                  </button>
                </>
              )}
            </p>

            {/* Always present while a file is open, so each new result is read out when it appears. */}
            <p className="ie-sr" role="status" aria-live="polite" aria-atomic="true" data-testid="import-announce">
              {announcement}
            </p>

            {running && (
              <p className="notice" role="status" data-testid="import-running">
                {t("importexport.import.running")}
              </p>
            )}

            {hasReport && (
              <section ref={report} className={problems ? "ie-report ie-report-problems" : "ie-report"} tabIndex={-1} aria-labelledby={`${ids}-result`} data-testid="import-report">
                <div id={`${ids}-result`}>
                  {session.status === "checked" && (
                    <p className={problems ? "notice" : "notice success"} data-testid="import-checked">
                      {t("importexport.import.checked", {
                        valid: t("importexport.import.validRows", { count: session.rowsValid }),
                        failed: t("importexport.import.failedRows", { count: session.rowsFailed }),
                      })}
                      {!problems && ` ${t("importexport.report.allValid")}`}
                    </p>
                  )}
                  {finished && (
                    <p className="notice success" data-testid="import-done">
                      {t("importexport.import.done", { count: session.rowsImported })}
                      {session.rowsUpdated > 0 && ` ${t("importexport.import.updated", { count: session.rowsUpdated })}`}
                      {session.rowsFailed > 0 && ` ${t("importexport.import.someFailed", { count: session.rowsFailed })}`}
                    </p>
                  )}
                  {failedRun && session.failure && (
                    <p className="notice error" data-testid="import-failed">
                      {session.failure}
                    </p>
                  )}
                </div>
                {session.rowsDuplicate > 0 && (session.status === "checked" || finished) && (
                  <p className="notice" data-testid="import-duplicates">
                    {t("importexport.import.duplicates", { count: session.rowsDuplicate })}
                  </p>
                )}
                {session.issues.length > 0 && !finished && <p className="ie-hint">{t("importexport.report.next")}</p>}
                {session.hasErrorFile && (
                  <p>
                    <a className="button" href={`${importBase(table)}/imports/${session.id}/errors`} download data-testid="import-errors">
                      {t("importexport.import.errorFile")}
                    </a>
                  </p>
                )}
                {session.issues.length > 0 && (
                  <div className="ie-issues-wrap" tabIndex={0} role="group" aria-labelledby={`${ids}-issues`}>
                    <table className="ie-issues" data-testid="import-issues">
                      <caption className="ie-caption" id={`${ids}-issues`}>
                        {t("importexport.issues.caption", { count: session.rowsFailed })}
                      </caption>
                      <thead>
                        <tr>
                          <th scope="col">{t("importexport.issues.row")}</th>
                          <th scope="col">{t("importexport.issues.field")}</th>
                          <th scope="col">{t("importexport.issues.problem")}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {session.issues.map((i, n) => (
                          <tr key={n}>
                            <td>{format.number(i.row)}</td>
                            <td dir="auto">{i.fieldLabel}</td>
                            <td dir="auto">{i.message}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </section>
            )}

            {mapped && (
              <>
                <details className="ie-mapping" open={mapOpen} onToggle={(e) => setMapOpen((e.currentTarget as HTMLDetailsElement).open)}>
                  <summary data-testid="import-mapping-toggle">{t("importexport.map.summary", { count: session.columns.length })}</summary>
                  <table className="ie-map" data-testid="import-mapping">
                    <caption className="ie-caption">{t("importexport.map.caption")}</caption>
                    <thead>
                      <tr>
                        <th scope="col">{t("importexport.map.column")}</th>
                        <th scope="col">{t("importexport.map.preview")}</th>
                        <th scope="col">{t("importexport.map.field")}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {session.columns.map((c) => (
                        <tr key={c.index}>
                          <th scope="row" dir="auto">
                            {c.header || t("importexport.map.noHeader", { number: c.index + 1 })}
                          </th>
                          <td className="ie-sample" dir="auto">
                            {c.sample.filter(Boolean).slice(0, 3).join(" · ")}
                          </td>
                          <td className="ie-field">
                            <SearchSelect
                              id={`${ids}-field-${c.index}`}
                              name={`field-${c.index}`}
                              value={c.field ?? ""}
                              options={fieldChoices}
                              empty={t("importexport.map.leaveOut")}
                              label={t("importexport.map.fieldFor", { column: c.header || String(c.index + 1) })}
                              disabled={busy || running}
                              onChange={(v) => void setField(c.index, v)}
                            />
                            {c.source === "memory" && <span className="ie-source">{t("importexport.map.memory")}</span>}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </details>
                {session.missingFields.length > 0 && (
                  <p className="notice" role="status" data-testid="import-missing">
                    {t("importexport.map.missing", { fields: session.missingFields.join(", ") })}
                  </p>
                )}
                <label className="ie-skip">
                  <input type="checkbox" checked={skip} onChange={(e) => setSkip(e.target.checked)} /> {t("importexport.import.skip")}
                </label>
                <div className="ie-skip">
                  <label htmlFor={`${ids}-duplicate`}>{t("importexport.import.onDuplicate")}</label>
                  <span className="ie-duplicate" data-testid="import-on-duplicate">
                    <SearchSelect
                      id={`${ids}-duplicate`}
                      name="onDuplicate"
                      value={onDuplicate}
                      options={duplicateChoices}
                      disabled={busy || running}
                      onChange={(v) => setOnDuplicate(v as "create" | "skip" | "update")}
                    />
                  </span>
                </div>
              </>
            )}
          </>
        )}
      </div>

      <div className="dialog-actions">
        {mapped && (
          <>
            <button type="button" className="button" disabled={busy || !ready} onClick={() => void run(true)} data-testid="import-check">
              {t("importexport.import.check")}
            </button>
            <button ref={runButton} type="button" className="button primary" disabled={busy || !ready} onClick={() => void run(false)} data-testid="import-run">
              {t("importexport.import.run", { count: session?.rowCount ?? 0 })}
            </button>
          </>
        )}
        <button ref={closeButton} type="button" className="button" onClick={finish}>
          {finished ? t("importexport.close") : t("importexport.cancel")}
        </button>
      </div>
    </Dialog>
  );
}
