import { useOverflowTitles } from "../overflowTitles";
import { createContext, useContext, useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent, type ReactNode } from "react";
import { Dialog } from "../dialog";
import { allowed, extensions, type RecordPanelItem } from "../extensions";
import { Icon } from "../icons";
import { useI18n } from "../i18n";
import { useSessionIfAny } from "../session";
import { navigate } from "../router";
import { chordForAria, chordKeys, useCommand, useShortcut } from "../shortcuts";
import type { RecordFormState } from "./useRecordForm";
import { SectionTabs } from "./SectionTabs";
import "./forms.css";

/** Moving through the records of the list the form was opened from. */
export type RecordNavigation = {
  previous?: () => void;
  next?: () => void;
  /** 1-based position of the record in the list, and the list's length, when known. */
  position?: number;
  total?: number;
};

/** A record printed as a document by a registered report (its id goes in the report's parameter). */
export type RecordDocument = { report: string; parameter: string; id: string };

/** The record a form shows, by kind (the server's audited record type, `schema.table`) and id:
 * the record panels every form offers (its history, p07) read it. No id: a new record. */
export type FormRecord = { type: string; id: string | null | undefined };

/** Whether the open record form is read-only: its sections disable their fields (tabs and
 * actions outside the sections stay usable). */
const FormContext = createContext<{ readOnly: boolean }>({ readOnly: false });

export const useFormReadOnly = () => useContext(FormContext).readOnly;

/** The keys every record form answers to (listed in the shortcut sheet while a form is open). */
export const formChords = {
  save: "Mod+KeyS",
  saveEnter: "Mod+Enter",
  discard: "Alt+KeyZ",
  next: "Alt+PageDown",
  previous: "Alt+PageUp",
  print: "Alt+KeyR",
} as const;

const keyHint = (chord: string) => chordKeys(chord).join("+");

/** One-line inputs in which Enter saves the record (as Ctrl+S does). Not a list of choices (a
 * lookup chooses with Enter), a multi-line text (Enter starts a new line), a checkbox, a button or
 * a select. */
export function savesOnEnter(target: EventTarget | null): boolean {
  return (
    target instanceof HTMLInputElement &&
    ["text", "email", "tel", "url", "number", "search", "password", "date", "datetime-local", "time", "month", "week"].includes(target.type) &&
    !target.readOnly &&
    !target.disabled &&
    target.getAttribute("role") !== "combobox"
  );
}

/**
 * The record form every module uses: a heading with the record's name, the toolbar (previous and
 * next record, print in English or Arabic, discard, save, close), the form's message and the
 * saved notice, then the module's sections and tabs. The same keys everywhere: Enter in a one-line
 * field, Ctrl+S or Ctrl+Enter saves, Alt+Z discards the changes, Alt+PageDown and Alt+PageUp move to the next and
 * previous record, Alt+R prints, Escape closes (asking first when there are unsaved changes).
 * A user who may not change the record sees it read-only, with the reason. After a failed save the
 * cursor goes to the first field the server refused.
 */
export function RecordForm<R, D>({
  form,
  title,
  subtitle,
  label,
  onClose,
  nav,
  document,
  readOnlyReason,
  actions,
  saveLabel,
  narrow,
  children,
  after,
  record,
  panels: panelItems = extensions.record,
}: {
  form: RecordFormState<R, D>;
  title: string;
  subtitle?: ReactNode;
  /** The form's accessible name (what kind of record), when the title alone does not say. */
  label?: string;
  onClose?: () => void;
  nav?: RecordNavigation;
  document?: RecordDocument;
  readOnlyReason?: string;
  actions?: ReactNode;
  saveLabel?: string;
  narrow?: boolean;
  children: ReactNode;
  /** Content below the form (related records that save on their own). */
  after?: ReactNode;
  /** The kind and id of the record the form shows: every record form names it, so the record
   * panels modules offer (its history) appear on every form (a web gate checks each form names it). */
  record: FormRecord;
  /** The record panels on offer (the modules' `record` extensions; a test may pass its own). */
  panels?: RecordPanelItem[];
}) {
  useOverflowTitles();
  const { t } = useI18n();
  const formRef = useRef<HTMLFormElement>(null);
  const bodyRef = useRef<HTMLDivElement>(null);
  const headingId = useId();
  const [asking, setAsking] = useState(false);
  const [printing, setPrinting] = useState(false);
  const editable = !form.readOnly;
  const recordPanels = useRecordPanels(record, form.isNew, form.record, panelItems);
  const { panels, panelProps, openPanels, setPanelOpen } = recordPanels;

  const save = async (event?: FormEvent) => {
    event?.preventDefault();
    await form.save();
  };

  // After a refused save the cursor goes to the first field the server named.
  useEffect(() => {
    const first = Object.keys(form.errors)[0];
    if (!first) return;
    formRef.current
      ?.querySelector<HTMLElement>(`[data-field="${first}"] input, [data-field="${first}"] select, [data-field="${first}"] textarea`)
      ?.focus();
  }, [form.errors]);

  // What to do once the changes are saved or given up: close the form (Escape, the close button),
  // or whatever way out asked (another screen, another record of the list).
  const leaving = useRef<(() => void) | null>(null);
  const leave = () => {
    const proceed = leaving.current ?? onClose;
    leaving.current = null;
    proceed?.();
  };
  useEffect(() => {
    const asker = form.leaveAsker;
    asker.current = (proceed) => {
      leaving.current = proceed;
      setAsking(true);
    };
    return () => {
      asker.current = null;
    };
  }, [form.leaveAsker]);

  const close = () => {
    if (!onClose) return;
    leaving.current = null;
    if (form.dirty) setAsking(true);
    else onClose();
  };

  const group = "forms.shortcut.group";
  useShortcut({ id: "forms.save", chord: formChords.save, labelKey: "forms.shortcut.save", groupKey: group, enabled: editable, run: () => void save() });
  useShortcut({ id: "forms.saveEnter", chord: formChords.saveEnter, labelKey: "forms.shortcut.save", groupKey: group, enabled: editable, run: () => void save() });
  useShortcut({ id: "forms.discard", chord: formChords.discard, labelKey: "forms.shortcut.discard", groupKey: group, enabled: editable, run: () => (form.dirty ? form.discard() : void form.undo()) });
  useShortcut({ id: "forms.next", chord: formChords.next, labelKey: "forms.shortcut.next", groupKey: group, enabled: Boolean(nav?.next), run: () => nav?.next?.() });
  useShortcut({ id: "forms.previous", chord: formChords.previous, labelKey: "forms.shortcut.previous", groupKey: group, enabled: Boolean(nav?.previous), run: () => nav?.previous?.() });
  useShortcut({ id: "forms.print", chord: formChords.print, labelKey: "forms.shortcut.print", groupKey: group, enabled: Boolean(document) && !form.isNew, run: () => setPrinting((p) => !p) });

  const onKeyDown = (event: KeyboardEvent<HTMLFormElement>) => {
    // Enter in a one-line field saves, the way a person finishing an entry expects (a field that
    // uses Enter itself, such as a lookup's open list, has taken it already).
    if (
      event.key === "Enter" &&
      !event.defaultPrevented &&
      !event.ctrlKey &&
      !event.metaKey &&
      !event.altKey &&
      !event.shiftKey &&
      !event.nativeEvent.isComposing &&
      savesOnEnter(event.target)
    ) {
      event.preventDefault();
      if (editable && !form.busy) void save();
      return;
    }
    if (event.key === "Escape" && !event.defaultPrevented && onClose) {
      event.preventDefault();
      if (printing) setPrinting(false);
      else close();
    }
  };

  if (form.status === "loading") {
    return (
      <div className="record-form" aria-busy="true">
        <p className="muted">{t("forms.loading")}</p>
      </div>
    );
  }
  if (form.status === "failed") {
    return (
      <div className="record-form">
        <div className="alert" role="alert">
          {form.message}
        </div>
        <div className="record-actions">
          <button type="button" className="button" onClick={form.reload}>
            {t("forms.reload")}
          </button>
          {onClose && (
            <button type="button" className="button" onClick={onClose}>
              {t("forms.close")}
            </button>
          )}
        </div>
      </div>
    );
  }

  return (
    <div className="record">
      <form
        ref={formRef}
        className={narrow ? "record-form narrow" : "record-form"}
        onSubmit={(e) => void save(e)}
        onKeyDown={onKeyDown}
        noValidate
        aria-labelledby={label ? undefined : headingId}
        aria-label={label}
        data-dirty={form.dirty || undefined}
      >
        <div className="record-header">
          <div className="record-title">
            <h2 id={headingId} tabIndex={-1}>
              {/* A saved record's title is its own name (data, kept as typed); a new record's is the product's text. */}
              {form.isNew ? title : <span translate="no">{title}</span>}
              {form.dirty && (
                <span className="record-dirty" title={t("forms.unsaved")}>
                  {" "}
                  ●<span className="visually-hidden">{t("forms.unsaved")}</span>
                </span>
              )}
            </h2>
            {subtitle && <div className="record-subtitle muted">{subtitle}</div>}
            {panels.map((item) => item.summary && <item.summary key={item.key} {...panelProps(item)} />)}
          </div>
          <div className="record-actions" role="toolbar" aria-label={t("forms.toolbar")}>
            {nav && (nav.previous || nav.next) && (
              <span className="record-nav">
                <button
                  type="button"
                  className="button icon"
                  disabled={!nav.previous}
                  onClick={() => nav.previous?.()}
                  title={`${t("forms.previous")} (${keyHint(formChords.previous)})`}
                  aria-label={t("forms.previous")}
                  aria-keyshortcuts={chordForAria(formChords.previous)}
                >
                  <Icon name="back" />
                </button>
                {nav.position !== undefined && nav.total !== undefined && (
                  <span className="muted record-position">{t("forms.position", { position: nav.position, total: nav.total })}</span>
                )}
                <button
                  type="button"
                  className="button icon"
                  disabled={!nav.next}
                  onClick={() => nav.next?.()}
                  title={`${t("forms.next")} (${keyHint(formChords.next)})`}
                  aria-label={t("forms.next")}
                  aria-keyshortcuts={chordForAria(formChords.next)}
                >
                  <Icon name="chevron" />
                </button>
              </span>
            )}
            {document && !form.isNew && <PrintMenu document={document} open={printing} setOpen={setPrinting} />}
            {panels.map((item) =>
              item.toolbar ? <item.toolbar key={item.key} {...panelProps(item)} /> : <PanelToggle key={item.key} item={item} record={panelProps(item).id} open={Boolean(openPanels[item.key])} setOpen={setPanelOpen(item.key)} />,
            )}
            {editable && form.dirty && (
              <button type="button" className="button" onClick={form.discard} title={keyHint(formChords.discard)} aria-keyshortcuts={chordForAria(formChords.discard)}>
                <Icon name="close" />
                {t("forms.discard")}
              </button>
            )}
            {actions}
            {editable && (
              <button
                type="submit"
                className="button primary"
                disabled={form.busy}
                title={`${t("forms.saveKeys.enter")} · ${keyHint(formChords.save)} · ${keyHint(formChords.saveEnter)}`}
                aria-keyshortcuts={`Enter ${chordForAria(formChords.save)} ${chordForAria(formChords.saveEnter)}`}
              >
                <Icon name="save" />
                {form.busy ? t("forms.saving") : (saveLabel ?? t("forms.save"))}
              </button>
            )}
            {onClose && (
              <button type="button" className="button" onClick={close} title={t("forms.closeHint")} aria-keyshortcuts="Escape">
                <Icon name="close" />
                {t("forms.close")}
              </button>
            )}
          </div>
        </div>
        {form.readOnly && (
          <div className="record-readonly" data-testid="record-read-only">
            <span className="badge">{t("forms.readOnly")}</span> {readOnlyReason ?? t("forms.readOnlyHint")}
          </div>
        )}
        {form.message && (
          <div className="alert" role="alert">
            {form.message}
            {form.conflict && (
              <button type="button" className="button link" onClick={form.reload}>
                {t("forms.reloadLatest")}
              </button>
            )}
          </div>
        )}
        {/* A completed entry the form saved on its own is announced by its field, under it, with
            Undo (FieldBinding.entrySaved): on a long form this place may be scrolled out of sight. */}
        {form.saved && !form.dirty && !form.autoSaved && (
          <div className="notice" role="status">
            {t("forms.saved")}
          </div>
        )}
        <FormContext.Provider value={{ readOnly: form.readOnly }}>
          <SectionTabs root={bodyRef} />
          <div className="record-body" ref={bodyRef}>{children}</div>
        </FormContext.Provider>
      </form>
      {panels.map((item) => (item.always || openPanels[item.key]) && <item.panel key={item.key} {...panelProps(item)} />)}
      {after}
      {asking && (
        <Dialog
          title={t("forms.leave.title")}
          onClose={() => {
            leaving.current = null;
            setAsking(false);
          }}
          className="confirm-dialog"
        >
          <p>{t("forms.leave.question")}</p>
          <div className="dialog-actions">
            <button
              type="button"
              className="button primary"
              onClick={async () => {
                setAsking(false);
                if (await form.save()) leave();
                else leaving.current = null;
              }}
            >
              {t("forms.leave.save")}
            </button>
            <button
              type="button"
              className="button"
              onClick={() => {
                setAsking(false);
                form.discard();
                leave();
              }}
            >
              {t("forms.leave.discard")}
            </button>
            <button
              type="button"
              className="button"
              onClick={() => {
                leaving.current = null;
                setAsking(false);
              }}
            >
              {t("forms.leave.keep")}
            </button>
          </div>
        </Dialog>
      )}
    </div>
  );
}

/** The record panels a record offers the signed-in user (none outside the app's session, none for
 * a new record), which are open, and what each is told; `copy` changes on every save. */
function useRecordPanels(record: FormRecord, isNew: boolean, copy: unknown, items: RecordPanelItem[]) {
  const session = useSessionIfAny();
  const recordId = !isNew && record.id ? record.id : null;
  const panels = recordId && session ? allowed(items, session.can) : [];
  const [openPanels, setOpenPanels] = useState<Record<string, boolean>>({});
  const setPanelOpen = (key: string) => (open: boolean) => setOpenPanels((current) => ({ ...current, [key]: open }));
  // Every save gives the record a new copy: panels that show what happened to it read again.
  const [revision, setRevision] = useState(0);
  const seen = useRef(copy);
  useEffect(() => {
    if (seen.current !== copy) {
      if (seen.current !== null) setRevision((r) => r + 1);
      seen.current = copy;
    }
  }, [copy]);
  const panelProps = (item: RecordPanelItem) => ({
    type: record.type,
    id: recordId!,
    revision,
    open: Boolean(openPanels[item.key]),
    setOpen: setPanelOpen(item.key),
  });
  return { panels, panelProps, openPanels, setPanelOpen };
}

/**
 * The record panels of a record shown without a record form (a screen that only shows a record to
 * a reader who may not change it): the same summaries, buttons, keys and panels a record form
 * offers, so a reader finds the record's history wherever the record is shown.
 */
export function RecordPanels({ record, copy, panels: panelItems = extensions.record }: { record: FormRecord; copy?: unknown; panels?: RecordPanelItem[] }) {
  const { t } = useI18n();
  const { panels, panelProps, openPanels, setPanelOpen } = useRecordPanels(record, false, copy ?? null, panelItems);
  if (panels.length === 0) return null;
  return (
    <div className="record-panels">
      {panels.map((item) => item.summary && <item.summary key={item.key} {...panelProps(item)} />)}
      <div className="record-actions" role="toolbar" aria-label={t("forms.toolbar")}>
        {panels.map((item) =>
          item.toolbar ? <item.toolbar key={item.key} {...panelProps(item)} /> : <PanelToggle key={item.key} item={item} record={panelProps(item).id} open={Boolean(openPanels[item.key])} setOpen={setPanelOpen(item.key)} />,
        )}
      </div>
      {panels.map((item) => (item.always || openPanels[item.key]) && <item.panel key={item.key} {...panelProps(item)} />)}
    </div>
  );
}

/** A record panel's toolbar button (pressed while the panel is open) and its key. */
function PanelToggle({ item, record, open, setOpen }: { item: RecordPanelItem; record: string; open: boolean; setOpen: (open: boolean) => void }) {
  const { t } = useI18n();
  const button = useRef<HTMLButtonElement>(null);
  // A command of the open record (the palette lists it), with the panel's key when it has one.
  useCommand({ id: `forms.panel.${item.key}`, chord: item.chord, labelKey: item.labelKey, groupKey: "forms.shortcut.group", record, run: () => setOpen(!open) });
  // The same panel shown (never hidden) for a record found in the command palette (Tab on it, "Show
  // the history"): kept out of the palette's list of this screen's commands, where the toggle is.
  useCommand({
    id: `forms.panel.${item.key}.show`,
    labelKey: item.paletteLabelKey ?? item.labelKey,
    groupKey: "forms.shortcut.group",
    palette: false,
    record,
    run: () => {
      setOpen(true);
      button.current?.focus();
    },
  });
  return (
    <button
      ref={button}
      type="button"
      className={open ? "button active" : "button"}
      aria-pressed={open}
      onClick={() => setOpen(!open)}
      title={item.chord ? `${t(item.labelKey)} (${keyHint(item.chord)})` : t(item.labelKey)}
      aria-keyshortcuts={item.chord ? chordForAria(item.chord) : undefined}
      data-record-panel={item.key}
    >
      <Icon name={item.key.includes("histor") || item.key.includes("audit") ? "history" : item.key.includes("attach") || item.key.includes("file") ? "attach" : "record"} />
      {t(item.labelKey)}
    </button>
  );
}

/** A group of fields under a heading; disabled while the form is read-only. */
export function FormSection({ title, children, columns = true }: { title?: string; children: ReactNode; columns?: boolean }) {
  const readOnly = useFormReadOnly();
  return (
    <fieldset className="form-section" disabled={readOnly}>
      {title && <legend>{title}</legend>}
      {columns ? <div className="form-grid">{children}</div> : children}
    </fieldset>
  );
}

/**
 * Tabs inside a form: arrow keys move between them (in the reading direction), Home and End go to
 * the first and last. Only the open tab is drawn (a tab that reads more, such as a history, reads it
 * when opened); the draft keeps every field, so saving sends them all.
 */
export function FormTabs({
  tabs,
  label,
  record,
  current: chosen,
  onSelect,
}: {
  tabs: { key: string; label: string; content: ReactNode; hidden?: boolean }[];
  label: string;
  /** The id of the record whose tabs these are: its "Open the … tab" commands act on that record (a
   * record action started from the command palette opens the tab of the record chosen, no other). */
  record?: string;
  /** The tab on show, when the screen keeps it (to open a tab from one of its own commands);
   * left out, the tabs keep it themselves. */
  current?: string;
  /** Told of every tab chosen (by click, arrow key or command). */
  onSelect?: (key: string) => void;
}) {
  const { dir, t } = useI18n();
  const shown = tabs.filter((tab) => !tab.hidden);
  const [own, setOwn] = useState(shown[0]?.key ?? "");
  const current = chosen ?? own;
  const setCurrent = (key: string) => {
    setOwn(key);
    onSelect?.(key);
  };
  const id = useId();
  const listRef = useRef<HTMLDivElement>(null);
  const select = (index: number) => {
    const tab = shown[(index + shown.length) % shown.length];
    if (!tab) return;
    setCurrent(tab.key);
    listRef.current?.querySelector<HTMLButtonElement>(`[data-tab="${tab.key}"]`)?.focus();
  };
  const onKey = (event: KeyboardEvent<HTMLDivElement>) => {
    const index = shown.findIndex((tab) => tab.key === current);
    const forward = dir === "rtl" ? "ArrowLeft" : "ArrowRight";
    const back = dir === "rtl" ? "ArrowRight" : "ArrowLeft";
    if (event.key === forward) select(index + 1);
    else if (event.key === back) select(index - 1);
    else if (event.key === "Home") select(0);
    else if (event.key === "End") select(shown.length - 1);
    else return;
    event.preventDefault();
  };
  return (
    <div className="form-tabs">
      {shown
        .filter((tab) => tab.key !== current)
        .map((tab) => (
          <TabCommand key={tab.key} tabKey={tab.key} record={record} label={t("forms.command.tab", { tab: tab.label })} onOpen={() => select(shown.indexOf(tab))} />
        ))}
      <div role="tablist" aria-label={label} ref={listRef} onKeyDown={onKey}>
        {shown.map((tab) => (
          <button
            key={tab.key}
            type="button"
            role="tab"
            id={`${id}-${tab.key}`}
            data-tab={tab.key}
            aria-selected={tab.key === current}
            aria-controls={`${id}-${tab.key}-panel`}
            tabIndex={tab.key === current ? 0 : -1}
            className={tab.key === current ? "form-tab active" : "form-tab"}
            onClick={() => setCurrent(tab.key)}
          >
            {tab.label}
          </button>
        ))}
      </div>
      {shown
        .filter((tab) => tab.key === current)
        .map((tab) => (
          <div key={tab.key} role="tabpanel" id={`${id}-${tab.key}-panel`} aria-labelledby={`${id}-${tab.key}`}>
            {tab.content}
          </div>
        ))}
    </div>
  );
}

/** "Open the Sign-in history tab" in the command palette, for each tab of the open record that is
 * not on show: the tab gets the focus, as when it is chosen with the arrow keys. */
function TabCommand({ tabKey, record, label, onOpen }: { tabKey: string; record?: string; label: string; onOpen: () => void }) {
  useCommand({ id: `forms.tab.${tabKey}`, labelKey: "forms.command.tab", label, groupKey: "forms.shortcut.group", record, run: onOpen });
  return null;
}

/** The address of a record document in the given language and format. */
export function documentUrl(document: RecordDocument, language: string, numerals: string, format: "pdf" | "json", disposition: "attachment" | "inline" = "attachment"): string {
  const query = new URLSearchParams({ [document.parameter]: document.id, format, language, numerals });
  if (format === "pdf") query.set("disposition", disposition);
  return `/api/reports/run/${document.report}?${query}`;
}

/** Print the record as a document: a PDF in English or in Arabic (laid out right to left), or the
 * document on screen. Alt+R opens it; arrow keys and Enter choose. */
function PrintMenu({ document, open, setOpen }: { document: RecordDocument; open: boolean; setOpen: (open: boolean) => void }) {
  const { t, numerals, language } = useI18n();
  const menuRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (open) menuRef.current?.querySelector<HTMLElement>("[role=menuitem]")?.focus();
  }, [open]);
  // The PDF in the screen's language first, so Alt+R then Enter prints in the language the user reads.
  const pdfs = [
    { language: "en", key: "forms.print.pdfEnglish", digits: "latn" },
    { language: "ar", key: "forms.print.pdfArabic", digits: numerals },
  ].sort((a, b) => Number(b.language === language) - Number(a.language === language));
  const onKey = (event: KeyboardEvent<HTMLDivElement>) => {
    const items = [...(menuRef.current?.querySelectorAll<HTMLElement>("[role=menuitem]") ?? [])];
    const index = items.indexOf(window.document.activeElement as HTMLElement);
    if (event.key === "ArrowDown") items[(index + 1) % items.length]?.focus();
    else if (event.key === "ArrowUp") items[(index - 1 + items.length) % items.length]?.focus();
    else if (event.key === "Escape") setOpen(false);
    else return;
    event.preventDefault();
    event.stopPropagation();
  };
  const showOnScreen = () => {
    setOpen(false);
    navigate(`/reports/catalog?${new URLSearchParams({ report: document.report, [document.parameter]: document.id, run: "1" })}`);
  };
  return (
    <span className="menu-anchor">
      <button
        type="button"
        className="button"
        aria-haspopup="menu"
        aria-expanded={open}
        onClick={() => setOpen(!open)}
        title={keyHint(formChords.print)}
        aria-keyshortcuts={chordForAria(formChords.print)}
      >
        {t("forms.print.open")}
      </button>
      {open && (
        <div className="menu" role="menu" ref={menuRef} onKeyDown={onKey} aria-label={t("forms.print.open")}>
          {pdfs.map((pdf) => (
            <a key={pdf.language} role="menuitem" className="menu-item" href={documentUrl(document, pdf.language, pdf.digits, "pdf")} download onClick={() => setOpen(false)}>
              {t(pdf.key)}
            </a>
          ))}
          <button type="button" role="menuitem" className="menu-item" onClick={showOnScreen}>
            {t("forms.print.screen")}
          </button>
        </div>
      )}
    </span>
  );
}

/**
 * The save and close keys for a form that is not a record form (a small dialog-like form such as
 * copying a role or changing one's password): Ctrl+S or Ctrl+Enter saves, the S matched by key
 * position (KeyboardEvent.code) so it also saves on an Arabic keyboard layout; AltGr (Ctrl+Alt)
 * never does; Escape closes. Record forms get the same keys from the shortcut registry.
 */
export function formKeys(event: KeyboardEvent<HTMLElement> | globalThis.KeyboardEvent, save: () => void, close: () => void) {
  if ((event.ctrlKey || event.metaKey) && !event.altKey && (event.key === "Enter" || event.code === "KeyS" || event.key.toLowerCase() === "s")) {
    event.preventDefault();
    save();
  } else if (event.key === "Escape") {
    event.preventDefault();
    close();
  }
}
