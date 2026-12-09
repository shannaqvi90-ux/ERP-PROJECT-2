import { useEffect, useMemo, useRef, useState } from "react";
import { useI18n } from "../../kernel/i18n";
import { useShortcut } from "../../kernel/shortcuts";

/** The parts of an OpenAPI 3.1 document this screen reads. */
type Schema = { $ref?: string; type?: string | string[]; description?: string };
type Parameter = { name: string; in: string; required?: boolean; description?: string; schema?: Schema };
type Media = { schema?: Schema; example?: unknown };
type Response = { description?: string; content?: Record<string, Media> };
type Operation = {
  operationId?: string;
  summary?: string;
  description?: string;
  tags?: string[];
  parameters?: Parameter[];
  requestBody?: { content?: Record<string, Media> };
  responses?: Record<string, Response>;
  "x-erp-permission"?: string;
  "x-erp-anonymous"?: string;
};
type Document = { info?: { title?: string; description?: string }; paths: Record<string, Record<string, Operation>> };

const documentPath = "/api/openapi/v1.json";

type Entry = { id: string; method: string; path: string; op: Operation; tag: string };

function entriesOf(document: Document): Entry[] {
  const methods = ["get", "post", "put", "patch", "delete"];
  const found: Entry[] = [];
  for (const [path, item] of Object.entries(document.paths)) {
    for (const method of methods) {
      const op = item[method];
      if (!op) continue;
      found.push({ id: `${method} ${path}`, method: method.toUpperCase(), path, op, tag: op.tags?.[0] ?? "other" });
    }
  }
  return found.sort((a, b) => a.tag.localeCompare(b.tag) || a.path.localeCompare(b.path) || methods.indexOf(a.method.toLowerCase()) - methods.indexOf(b.method.toLowerCase()));
}

/** A curl line that makes the call with an API token, with the example body when the call has one. */
export function curlOf(entry: Entry, origin: string): string {
  const url = `${origin}${entry.path.replace(/\{[^}]+\}/g, (m) => `<${m.slice(1, -1)}>`)}`;
  const lines = [`curl -X ${entry.method} '${url}'`, `  -H 'Authorization: Bearer <token>'`];
  const body = entry.op.requestBody?.content?.["application/json"];
  if (body) {
    lines.push(`  -H 'Content-Type: application/json'`);
    lines.push(`  -d '${JSON.stringify(body.example ?? {})}'`);
  }
  return lines.join(" \\\n");
}

/**
 * The interactive API reference: every operation of the generated OpenAPI document, grouped by area, searchable
 * by path, summary and permission ("/" searches, the arrow keys move, Enter opens). An operation shows what it
 * does, the permission it needs, its parameters, an example request and answer, every error it can give and a
 * curl line; a read can be tried right here with the signed-in session.
 */
export function ApiReferencePage() {
  const { t } = useI18n();
  const [document, setDocument] = useState<Document | null>(null);
  const [failed, setFailed] = useState(false);
  const [query, setQuery] = useState("");
  const [selected, setSelected] = useState<string | null>(null);
  const search = useRef<HTMLInputElement>(null);
  useShortcut({ id: "integrations.api.search", chord: "Slash", labelKey: "integrations.api.search", groupKey: "integrations.shortcut.group", run: () => search.current?.focus() });

  useEffect(() => {
    const controller = new AbortController();
    fetch(documentPath, { signal: controller.signal, headers: { Accept: "application/json" } })
      .then((response) => (response.ok ? (response.json() as Promise<Document>) : Promise.reject(new Error(String(response.status)))))
      .then(setDocument, (error: unknown) => {
        if (!controller.signal.aborted) setFailed(error instanceof Error);
      });
    return () => controller.abort();
  }, []);

  const all = useMemo(() => (document ? entriesOf(document) : []), [document]);
  const shown = useMemo(() => {
    const words = query.toLowerCase().split(/\s+/).filter(Boolean);
    return all.filter((e) => {
      const hay = `${e.method} ${e.path} ${e.op.summary ?? ""} ${e.op["x-erp-permission"] ?? ""} ${e.tag}`.toLowerCase();
      return words.every((w) => hay.includes(w));
    });
  }, [all, query]);
  const current = shown.find((e) => e.id === selected) ?? null;

  function onKeyDown(event: React.KeyboardEvent) {
    if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
    event.preventDefault();
    const index = shown.findIndex((e) => e.id === selected);
    const next = shown[Math.min(shown.length - 1, Math.max(0, index + (event.key === "ArrowDown" ? 1 : -1)))];
    if (next) setSelected(next.id);
  }

  if (failed) {
    return (
      <div className="alert" role="alert">
        {t("integrations.api.failed")}
      </div>
    );
  }
  if (!document) return <p className="ig-hint">{t("integrations.api.loading")}</p>;

  let lastTag = "";
  return (
    <div className="ig-api">
      <section className="ig-api-list" aria-label={t("integrations.api.operations")}>
        <h1>{t("integrations.api.title")}</h1>
        <p className="ig-hint">{t("integrations.api.intro")}</p>
        <dl className="ig-facts">
          <dt>{t("integrations.api.signIn")}</dt>
          <dd>{t("integrations.api.signInText")}</dd>
          <dt>{t("integrations.api.errors")}</dt>
          <dd>{t("integrations.api.errorsText")}</dd>
          <dt>{t("integrations.api.document")}</dt>
          <dd dir="ltr" translate="no">{documentPath}</dd>
        </dl>
        <input
          ref={search}
          type="search"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          onKeyDown={onKeyDown}
          placeholder={t("integrations.api.searchPlaceholder")}
          aria-label={t("integrations.api.searchPlaceholder")}
          aria-keyshortcuts="/"
        />
        <p className="ig-hint" role="status">
          {t("integrations.api.count", { count: shown.length })}
        </p>
        <ul className="ig-ops" role="listbox" aria-label={t("integrations.api.operations")} onKeyDown={onKeyDown}>
          {shown.map((entry) => {
            const heading = entry.tag !== lastTag;
            lastTag = entry.tag;
            return (
              <li key={entry.id} role="presentation">
                {heading && <h2 className="ig-tag" translate="no">{entry.tag}</h2>}
                <button type="button" role="option" aria-selected={entry.id === selected} className={entry.id === selected ? "ig-op active" : "ig-op"} onClick={() => setSelected(entry.id)}>
                  <span className={`ig-method ig-m-${entry.method.toLowerCase()}`} dir="ltr">
                    {entry.method}
                  </span>
                  <span className="ig-path" dir="ltr" translate="no">
                    {entry.path}
                  </span>
                  <span className="ig-summary" lang="en">{entry.op.summary}</span>
                </button>
              </li>
            );
          })}
        </ul>
      </section>
      <section className="ig-api-detail" aria-label={t("integrations.api.detail")}>
        {current ? <OperationView entry={current} /> : <p className="ig-hint">{t("integrations.api.pick")}</p>}
      </section>
    </div>
  );
}

function OperationView({ entry }: { entry: Entry }) {
  const { t } = useI18n();
  const op = entry.op;
  const body = op.requestBody?.content?.["application/json"];
  const permission = op["x-erp-permission"];
  const [result, setResult] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  useEffect(() => setResult(null), [entry.id]);
  const tryable = entry.method === "GET" && !entry.path.includes("{");

  async function tryIt() {
    setBusy(true);
    try {
      const response = await fetch(entry.path, { headers: { Accept: "application/json" }, credentials: "same-origin" });
      const text = await response.text();
      let pretty = text;
      try {
        pretty = JSON.stringify(JSON.parse(text), null, 2);
      } catch {
        /* not JSON: shown as it came */
      }
      setResult(`${response.status}\n${pretty.length > 4000 ? `${pretty.slice(0, 4000)}\n…` : pretty}`);
    } catch (error) {
      setResult(error instanceof Error ? error.message : String(error));
    } finally {
      setBusy(false);
    }
  }

  return (
    <article>
      <h2>
        <span className={`ig-method ig-m-${entry.method.toLowerCase()}`} dir="ltr">
          {entry.method}
        </span>{" "}
        <span dir="ltr" translate="no">{entry.path}</span>
      </h2>
      <p lang="en">{op.summary}</p>
      <p className="ig-hint">{permission ? t("integrations.api.needs", { permission }) : t("integrations.api.anonymous", { reason: op["x-erp-anonymous"] ?? "" })}</p>
      {(op.parameters?.length ?? 0) > 0 && (
        <>
          <h3>{t("integrations.api.parameters")}</h3>
          <table className="ig-table">
            <tbody>
              {op.parameters!.map((p) => (
                <tr key={`${p.in}:${p.name}`}>
                  <td dir="ltr">
                    <code>{p.name}</code>
                  </td>
                  <td>{p.in}</td>
                  <td lang="en">{p.description}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
      {body && (
        <>
          <h3>{t("integrations.api.request")}</h3>
          <pre className="ig-code" dir="ltr">{JSON.stringify(body.example ?? {}, null, 2)}</pre>
        </>
      )}
      <h3>{t("integrations.api.responses")}</h3>
      <table className="ig-table">
        <tbody>
          {Object.entries(op.responses ?? {}).map(([status, response]) => (
            <tr key={status}>
              <td className="num" dir="ltr">
                {status}
              </td>
              <td lang="en">{response.description}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {Object.entries(op.responses ?? {})
        .filter(([status]) => status.startsWith("2"))
        .map(([status, response]) => {
          const example = response.content?.["application/json"]?.example;
          return example === undefined ? null : (
            <div key={status}>
              <h3>{t("integrations.api.answer", { status })}</h3>
              <pre className="ig-code" dir="ltr">{JSON.stringify(example, null, 2)}</pre>
            </div>
          );
        })}
      <h3>{t("integrations.api.curl")}</h3>
      <pre className="ig-code" dir="ltr">{curlOf(entry, window.location.origin)}</pre>
      {tryable && (
        <p>
          <button type="button" className="button" disabled={busy} onClick={() => void tryIt()}>
            {t("integrations.api.try")}
          </button>
        </p>
      )}
      {result && (
        <pre className="ig-code" dir="ltr" aria-live="polite">
          {result}
        </pre>
      )}
    </article>
  );
}
