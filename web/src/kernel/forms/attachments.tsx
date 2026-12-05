import { useCallback, useEffect, useId, useRef, useState, useSyncExternalStore, type DragEvent } from "react";
import { api, ApiError, sessionEndedEvent } from "../api";
import { identityScoped } from "../deviceState";
import { Dialog } from "../dialog";
import { requestLanguage, useI18n } from "../i18n";
import "./attachments.css";

/**
 * The files attached to a record (p11), as a section under its form: a list of the files with their
 * size, who added them and when, Add files (a button, and files dropped on the section; several at
 * once), Preview for images and PDF, Download and Delete. Reading follows the record's read
 * permission (`canRead`), adding and deleting its write permission (`canWrite`) where the record may be changed (the list's
 * `canChange`); the server checks
 * both again, with the size and the kind of every file. The record's module renders it with
 * its own kind of record (`schema.table`), the one it registered with `AttachmentRecord`.
 */
export type Attachment = {
  id: string;
  name: string;
  contentType: string;
  sizeBytes: number;
  sha256: string;
  previewable: boolean;
  createdAt: string;
  createdBy: string | null;
  createdByName: string | null;
  createdByNameAr: string | null;
};

/** `canChange`: the server's answer to whether this user may add and delete this record's files (the record's company, its branches, the
 * workspace: a permission held in another company does not count here). */
type AttachmentList = { items: Attachment[]; total: number; maxFiles: number; maxFileBytes: number; extensions: string[]; canChange: boolean };

type Progress = { key: number; name: string; state: "uploading" | "failed"; message?: string };

/** What the record's screen knows of its files, kept for the parts of the screen that show them away from the section (the toolbar's
 * paperclip with the count, the line of file names under the heading). The section is the one that reads them. */
type StoredFiles = { total: number; items: Attachment[] };
const stored = identityScoped<string, StoredFiles>();
const watchers = new Set<() => void>();
export const attachmentsKey = (recordType: string, recordId: string) => `${recordType}/${recordId}`;
function publish(key: string, value: StoredFiles | null) {
  if (value) stored.set(key, value);
  else stored.delete(key);
  watchers.forEach((w) => w());
}
export function useStoredAttachments(recordType: string, recordId: string): StoredFiles | null {
  const key = attachmentsKey(recordType, recordId);
  return useSyncExternalStore(
    (notify) => {
      watchers.add(notify);
      return () => void watchers.delete(notify);
    },
    () => stored.get(key) ?? null,
  );
}

/** Shows one of the record's files in the viewer (the section opens it), from the line of names under the heading. */
const openEvent = "erp:attachments-open";
export const openAttachment = (recordType: string, recordId: string, fileId: string) =>
  window.dispatchEvent(new CustomEvent(openEvent, { detail: { key: attachmentsKey(recordType, recordId), fileId } }));

/** A file to show as soon as its record's files have loaded (the command palette opens a record and wants one of its files shown). */
const pendingOpens = identityScoped<"open", { key: string; fileId: string }>();
export const showAttachmentWhenLoaded = (recordType: string, recordId: string, fileId: string) => {
  pendingOpens.set("open", { key: attachmentsKey(recordType, recordId), fileId });
};

/** Takes the user to the record's files: scrolls the section into view and puts the cursor on the first file
 * (on Add files when there is none), so Enter opens it. */
export function revealAttachments() {
  const section = document.querySelector<HTMLElement>('[data-testid="attachments"]');
  if (!section) return;
  // Only the panel the record scrolls in moves. scrollIntoView also scrolls every ancestor, the page itself included, which some
  // positioned parts of a form make taller than the window: the whole screen moved up and left a blank band at the bottom
  // (critic p11 round 4). The record's sticky header stays over the panel's top, so the section stops below it.
  const pane = scrollingParent(section);
  if (pane) {
    const header = pane.querySelector<HTMLElement>(".record-header");
    pane.scrollTop += section.getBoundingClientRect().top - pane.getBoundingClientRect().top - (header?.offsetHeight ?? 0);
  } else {
    section.scrollIntoView?.({ block: "start" });
  }
  (section.querySelector<HTMLElement>("tbody tr .button.link, tbody tr a") ?? section.querySelector<HTMLElement>("button.button"))?.focus({ preventScroll: true });
}

/** The nearest ancestor that scrolls its content (the list's record pane, a page's main area), or null. */
function scrollingParent(element: HTMLElement): HTMLElement | null {
  for (let parent = element.parentElement; parent && parent !== document.body; parent = parent.parentElement) {
    const overflow = getComputedStyle(parent).overflowY;
    if ((overflow === "auto" || overflow === "scroll") && parent.scrollHeight > parent.clientHeight) return parent;
  }
  return null;
}

const base = (recordType: string, recordId: string) => `/api/attachments/${recordType}/${recordId}/files`;

/** A file is addressed by its own id: the file knows its record. */
const fileBase = (recordType: string, fileId: string) => `/api/attachments/${recordType}/files/${fileId}`;

/** The address of a file's bytes (inline shows an image or PDF in the page instead of saving it). */
export const attachmentUrl = (recordType: string, fileId: string, inline = false) => `${fileBase(recordType, fileId)}/content${inline ? "?inline=true" : ""}`;

/** bytes / unit rounded to one decimal, as the decimal string "12.3" (whole-number arithmetic, no binary fractions shown). */
const tenths = (bytes: number, unit: number) => {
  const n = Math.round((bytes * 10) / unit);
  return `${Math.floor(n / 10)}.${n % 10}`;
};

const extensionOf = (name: string) => {
  const dot = name.lastIndexOf(".");
  return dot > 0 && dot < name.length - 1 ? name.slice(dot + 1).toLowerCase() : "";
};

/** A small text file shown as text (never as a page): read from the download, set into a pre element. */
function TextView({ url, name, onShown }: { url: string; name: string; onShown: () => void }) {
  const { t } = useI18n();
  const [text, setText] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    const controller = new AbortController();
    setText(null);
    setFailed(false);
    fetch(url, { credentials: "same-origin", signal: controller.signal, headers: { "X-Erp-Request": "1" } })
      .then((response) => (response.ok ? response.text() : Promise.reject(new Error(String(response.status)))))
      .then(
        (body) => {
          setText(body);
          onShown();
        },
        () => !controller.signal.aborted && setFailed(true),
      );
    return () => controller.abort();
  }, [url]);
  if (failed) return <p className="alert" role="alert">{t("attachments.loadFailed")}</p>;
  return (
    <pre className="attachments-text" dir="auto" tabIndex={0} aria-label={name} aria-busy={text === null}>
      {text ?? t("attachments.loading")}
    </pre>
  );
}

export function AttachmentsSection({ recordType, recordId, canRead, canWrite }: { recordType: string; recordId: string; canRead: boolean; canWrite: boolean }) {
  const { t, language, format } = useI18n();
  const [list, setList] = useState<AttachmentList | null>(null);
  const [loadFailed, setLoadFailed] = useState(false);
  const [progress, setProgress] = useState<Progress[]>([]);
  const [dragging, setDragging] = useState(false);
  const [previewing, setPreviewing] = useState<Attachment | null>(null);
  // The id of the file whose bytes the viewer has received (the viewer says so, for a reader and for a test).
  const [shown, setShown] = useState<string | null>(null);
  const settling = useRef<number | undefined>(undefined);
  /** A frame (the browser's PDF viewer) lays itself out a moment after it has loaded: it is shown as ready once it has. */
  const settle = (id: string) => {
    window.clearTimeout(settling.current);
    settling.current = window.setTimeout(() => setShown(id), 200);
  };
  useEffect(() => () => window.clearTimeout(settling.current), []);
  const [removing, setRemoving] = useState<Attachment | null>(null);
  const [removeFailed, setRemoveFailed] = useState(false);
  const [announce, setAnnounce] = useState("");
  const input = useRef<HTMLInputElement>(null);
  const counter = useRef(0);
  const depth = useRef(0);
  const headingId = useId();

  const load = useCallback(
    async (signal?: AbortSignal) => {
      try {
        const page = await api<AttachmentList>("GET", base(recordType, recordId), undefined, signal ? { signal } : {});
        setList(page);
        setLoadFailed(false);
      } catch (error) {
        if (!(error instanceof DOMException && error.name === "AbortError")) setLoadFailed(true);
      }
    },
    [recordType, recordId],
  );

  useEffect(() => {
    if (!canRead) return;
    const controller = new AbortController();
    setList(null);
    void load(controller.signal);
    return () => controller.abort();
  }, [canRead, load]);

  const key = attachmentsKey(recordType, recordId);
  useEffect(() => {
    if (!list) return;
    publish(key, { total: list.total, items: list.items });
    const pending = pendingOpens.get("open");
    if (pending?.key === key) {
      const wanted = list.items.find((i) => i.id === pending.fileId);
      pendingOpens.delete("open");
      if (wanted) setPreviewing(wanted);
    }
  }, [key, list]);
  useEffect(() => () => publish(key, null), [key]);
  useEffect(() => {
    const open = (event: Event) => {
      const { key: wanted, fileId } = (event as CustomEvent<{ key: string; fileId: string }>).detail;
      const file = wanted === key ? stored.get(key)?.items.find((i) => i.id === fileId) : undefined;
      if (file) setPreviewing(file);
    };
    window.addEventListener(openEvent, open);
    return () => window.removeEventListener(openEvent, open);
  }, [key]);

  if (!canRead) return null;

  // Add files and Delete are offered only when the user holds the write permission and the server says this record may be changed by
  // them (critic p11 round 4: a form read-only for a user offered both); until the list has loaded, neither is.
  const writable = canWrite && list?.canChange === true;

  const maxBytes = list?.maxFileBytes ?? 20 * 1024 * 1024;
  const extensions = list?.extensions ?? [];
  const size = (bytes: number) =>
    bytes >= 1024 * 1024
      ? t("attachments.size.mb", { value: format.decimal(tenths(bytes, 1024 * 1024), 1) })
      : bytes >= 1024
        ? t("attachments.size.kb", { value: format.decimal(tenths(bytes, 1024), 1) })
        : t("attachments.size.bytes", { count: bytes });

  /** The reason a file cannot be attached, before anything is sent (the server checks again). */
  function refusal(file: File): string | null {
    if (file.size === 0) return t("attachments.empty");
    if (file.size > maxBytes) return t("attachments.tooLarge", { megabytes: Math.floor(maxBytes / (1024 * 1024)) });
    if (extensions.length > 0 && !extensions.includes(extensionOf(file.name))) return t("attachments.type");
    return null;
  }

  async function send(file: File): Promise<Attachment | null> {
    const response = await fetch(base(recordType, recordId), {
      method: "POST",
      headers: { "X-Erp-Request": "1", "X-File-Name": encodeURIComponent(file.name), "Content-Type": "application/octet-stream", Accept: "application/json", "Accept-Language": requestLanguage() },
      credentials: "same-origin",
      body: file,
    });
    if (response.ok) {
      // The answer is read to its end: a request is finished only when its body is, and the page's own tracking of requests
      // (and a test's) waits for that.
      return (JSON.parse(await response.text()) as Attachment | null) ?? null;
    }
    if (response.status === 401) window.dispatchEvent(new Event(sessionEndedEvent));
    let message = `HTTP ${response.status}`;
    try {
      const body = (await response.json()) as { title?: string };
      if (body.title) message = body.title;
    } catch {
      // A body that is not a problem: the status says it.
    }
    throw new ApiError(response.status, { title: message });
  }

  async function add(files: File[]) {
    if (!writable || files.length === 0) return;
    setAnnounce("");
    const entries = files.map((file) => ({ file, key: ++counter.current }));
    const first: Progress[] = [];
    const sendable = entries.filter(({ file, key }) => {
      const reason = refusal(file);
      if (reason) first.push({ key, name: file.name, state: "failed", message: reason });
      return reason === null;
    });
    setProgress((current) => [...current, ...first, ...sendable.map(({ file, key }) => ({ key, name: file.name, state: "uploading" as const }))]);
    // A few at a time: several files go up together without one tying up the connection.
    let next = 0;
    let added = 0;
    const worker = async () => {
      while (next < sendable.length) {
        const { file, key } = sendable[next++]!;
        try {
          const made = await send(file);
          added++;
          // The file is listed as soon as the server has stored it; the list is read again when the batch is done.
          if (made) setList((current) => (current ? { ...current, items: [made, ...current.items.filter((i) => i.id !== made.id)], total: current.total + 1 } : current));
          setProgress((current) => current.filter((p) => p.key !== key));
        } catch (error) {
          setProgress((current) => current.map((p) => (p.key === key ? { ...p, state: "failed", message: error instanceof Error ? error.message : String(error) } : p)));
        }
      }
    };
    await Promise.all(Array.from({ length: Math.min(3, sendable.length) }, worker));
    // Every file the server answered is listed already; the list is read again only when a file did not go (it may have been stored
    // before the connection failed).
    if (added < sendable.length) await load();
    if (added > 0) setAnnounce(t("attachments.added", { count: added }));
  }

  function onDrag(event: DragEvent, entering: boolean | null) {
    if (!writable || !event.dataTransfer?.types.includes("Files")) return;
    event.preventDefault();
    if (entering === true) depth.current++;
    if (entering === false) depth.current = Math.max(0, depth.current - 1);
    setDragging(entering === null ? true : depth.current > 0);
  }

  function onDrop(event: DragEvent) {
    if (!writable || !event.dataTransfer?.types.includes("Files")) return;
    event.preventDefault();
    depth.current = 0;
    setDragging(false);
    void add([...event.dataTransfer.files]);
  }

  async function remove(file: Attachment) {
    try {
      await api<void>("DELETE", fileBase(recordType, file.id));
      setRemoving(null);
      setRemoveFailed(false);
      setAnnounce(t("attachments.removed", { name: file.name }));
      await load();
    } catch (error) {
      if (error instanceof ApiError && error.status === 404) {
        setRemoving(null);
        await load();
      } else {
        setRemoveFailed(true);
      }
    }
  }

  const items = list?.items ?? [];
  const previewable = items.filter((i) => i.previewable);
  const step = (direction: 1 | -1) => {
    if (!previewing || previewable.length < 2) return;
    const index = previewable.findIndex((i) => i.id === previewing.id);
    setPreviewing(previewable[(index + direction + previewable.length) % previewable.length]!);
  };
  const who = (file: Attachment) => (language === "ar" ? file.createdByNameAr || file.createdByName : file.createdByName) ?? "";

  return (
    <section
      className={`record-section attachments${dragging ? " dragging" : ""}`}
      aria-labelledby={headingId}
      onDragEnter={(e) => onDrag(e, true)}
      onDragOver={(e) => onDrag(e, null)}
      onDragLeave={(e) => onDrag(e, false)}
      onDrop={onDrop}
      data-testid="attachments"
    >
      <div className="attachments-head">
        <h3 id={headingId}>{t("attachments.title", { count: list?.total ?? 0 })}</h3>
        {writable && (
          <>
            <button type="button" className="button" onClick={() => input.current?.click()}>
              {t("attachments.add")}
            </button>
            <input
              ref={input}
              type="file"
              multiple
              hidden
              tabIndex={-1}
              aria-label={t("attachments.add")}
              accept={extensions.map((e) => `.${e}`).join(",")}
              onChange={(event) => {
                const files = [...(event.target.files ?? [])];
                event.target.value = "";
                void add(files);
              }}
            />
          </>
        )}
      </div>
      {writable && <p className="muted attachments-hint">{t("attachments.hint", { megabytes: Math.floor(maxBytes / (1024 * 1024)) })}</p>}
      {canWrite && list && !list.canChange && (
        <p className="muted attachments-hint" data-testid="attachments-read-only">
          {t("attachments.readOnly")}
        </p>
      )}
      {dragging && (
        <div className="attachments-drop" role="presentation">
          {t("attachments.drop")}
        </div>
      )}
      {/* A live region without the status role: the form's own "Saved." notice is the one status on the screen
          (drivers and tests wait for it), and an empty status region would answer them early. */}
      <div className="visually-hidden" aria-live="polite">
        {announce}
      </div>
      {progress.length > 0 && (
        <ul className="attachments-progress" aria-label={t("attachments.progress")}>
          {progress.map((p) => (
            <li key={p.key} className={p.state === "failed" ? "failed" : undefined} role={p.state === "failed" ? "alert" : undefined}>
              <bdi>{p.name}</bdi>: {p.state === "uploading" ? t("attachments.uploading") : p.message}
              {p.state === "failed" && (
                <button type="button" className="button link" onClick={() => setProgress((current) => current.filter((x) => x.key !== p.key))}>
                  {t("attachments.dismiss")}
                </button>
              )}
            </li>
          ))}
        </ul>
      )}
      {loadFailed && (
        <p className="alert" role="alert">
          {t("attachments.loadFailed")}{" "}
          <button type="button" className="button link" onClick={() => void load()}>
            {t("attachments.retry")}
          </button>
        </p>
      )}
      {list && items.length === 0 && !loadFailed && <p className="muted">{t("attachments.none")}</p>}
      {items.length > 0 && (
        <table className="grid compact">
          <thead>
            <tr>
              <th scope="col">{t("attachments.name")}</th>
              <th scope="col" className="attachments-extra">{t("attachments.size")}</th>
              <th scope="col">{t("attachments.addedBy")}</th>
              <th scope="col" className="attachments-extra">{t("attachments.addedOn")}</th>
              <th scope="col">
                <span className="visually-hidden">{t("attachments.actions")}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {items.map((file) => (
              <tr key={file.id}>
                <td className="attachments-file">
                  {file.previewable ? (
                    <button type="button" className="button link" onClick={() => setPreviewing(file)} aria-label={t("attachments.previewFile", { name: file.name })}>
                      <bdi>{file.name}</bdi>
                    </button>
                  ) : (
                    <a href={attachmentUrl(recordType, file.id)} download={file.name}>
                      <bdi>{file.name}</bdi>
                    </a>
                  )}
                </td>
                <td className="attachments-extra">{size(file.sizeBytes)}</td>
                <td>{who(file)}</td>
                <td className="attachments-extra">{format.dateTime(file.createdAt)}</td>
                <td className="attachments-actions">
                  {file.previewable && (
                    <button type="button" className="button" onClick={() => setPreviewing(file)} aria-label={t("attachments.previewFile", { name: file.name })}>
                      {t("attachments.preview")}
                    </button>
                  )}
                  <a className="button" href={attachmentUrl(recordType, file.id)} download={file.name} aria-label={t("attachments.downloadFile", { name: file.name })}>
                    {t("attachments.download")}
                  </a>
                  {writable && (
                    <button
                      type="button"
                      className="button"
                      onClick={() => {
                        setRemoveFailed(false);
                        setRemoving(file);
                      }}
                      aria-label={t("attachments.deleteFile", { name: file.name })}
                    >
                      {t("attachments.delete")}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {previewing && (
        <Dialog title={previewing.name} onClose={() => setPreviewing(null)} className="attachments-preview">
          <div
            className="attachments-view"
            data-loaded={shown === previewing.id ? "true" : "false"}
            aria-busy={shown !== previewing.id}
            onKeyDown={(event) => {
              // Next and previous file in the reading direction.
              if (event.key === "ArrowRight" || event.key === "ArrowLeft") {
                event.preventDefault();
                step((event.key === "ArrowRight") === (language !== "ar") ? 1 : -1);
              }
            }}
          >
            {previewing.contentType.startsWith("image/") ? (
              <img src={attachmentUrl(recordType, previewing.id, true)} alt={previewing.name} onLoad={() => setShown(previewing.id)} onError={() => setShown(previewing.id)} />
            ) : previewing.contentType.startsWith("text/") ? (
              <TextView url={attachmentUrl(recordType, previewing.id)} name={previewing.name} onShown={() => setShown(previewing.id)} />
            ) : (
              <iframe src={attachmentUrl(recordType, previewing.id, true)} title={previewing.name} onLoad={() => settle(previewing.id)} />
            )}
          </div>
          <div className="dialog-actions">
            {previewable.length > 1 && (
              <>
                <button type="button" className="button" onClick={() => step(-1)}>
                  {t("attachments.previous")}
                </button>
                <button type="button" className="button" onClick={() => step(1)}>
                  {t("attachments.next")}
                </button>
              </>
            )}
            <a className="button" href={attachmentUrl(recordType, previewing.id)} download={previewing.name}>
              {t("attachments.download")}
            </a>
            <button type="button" className="button primary" onClick={() => setPreviewing(null)}>
              {t("attachments.close")}
            </button>
          </div>
        </Dialog>
      )}
      {removing && (
        <Dialog title={t("attachments.deleteTitle")} onClose={() => setRemoving(null)}>
          <p>{t("attachments.deleteAsk", { name: removing.name })}</p>
          {removeFailed && (
            <p className="alert" role="alert">
              {t("attachments.deleteFailed")}
            </p>
          )}
          <div className="dialog-actions">
            <button type="button" className="button" onClick={() => setRemoving(null)}>
              {t("attachments.cancel")}
            </button>
            <button type="button" className="button primary" onClick={() => void remove(removing)}>
              {t("attachments.delete")}
            </button>
          </div>
        </Dialog>
      )}
    </section>
  );
}
