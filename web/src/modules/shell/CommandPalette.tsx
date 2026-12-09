import { useOverflowTitles } from "../../kernel/overflowTitles";
import { useEffect, useId, useMemo, useRef, useState, type KeyboardEvent } from "react";
import { Dialog } from "../../kernel/dialog";
import { allowed, extensions, type PaletteItem, type PaletteSource } from "../../kernel/extensions";
import { Icon, type IconName } from "../../kernel/icons";
import { useI18n } from "../../kernel/i18n";
import { navigate } from "../../kernel/router";
import { Keys, useCommandList } from "../../kernel/shortcuts";
import { useSession } from "../../kernel/session";
import { commandEntries, recordActionEntries, type RecordActionStart } from "./paletteActions";
import { rank, score } from "./paletteSearch";

type Translate = ReturnType<typeof useI18n>["t"];

/** One line of the palette: a screen, an action or a record. */
export type PaletteEntry = {
  id: string;
  title: string;
  subtitle?: string;
  /** Extra texts matched against the query (the other language's title, a path, keywords). */
  keywords: string[];
  icon: IconName;
  chord?: string;
  path?: string;
  run?: () => void | Promise<void>;
  ltr?: boolean;
  /** A module action that runs this screen command once its screen is open: hidden while the
   * screen on show offers the same command itself (it is listed under "On this screen"). */
  command?: { id: string; screen: string };
  /** Asked when the palette opens; the entry is offered only once it answers true. */
  available?: () => Promise<boolean>;
  /** The record this entry stands for: Tab lists what can be done with it. */
  record?: PaletteItem;
  /** The kind of record it is (its source's `type`), whose record actions and panels Tab lists. */
  recordType?: string;
};

type Section = { key: string; label: string; entries: PaletteEntry[]; status?: "searching" | "failed" };

type SourceState = { status: "searching" | "done" | "failed"; items: PaletteItem[]; total?: number };

/** Records shown per source; the "show all matches" entry leads to the rest. */
const shownPerSource = 8;

const debounceMs = 120;

/**
 * Ctrl+K (⌘K): type to reach any screen, action or record. The commands of the screen on show come
 * first ("On this screen": New user, Print or export the list, Copy role ...), then screens and
 * actions (the shell's and those modules offer from anywhere), matched at once in either language;
 * record sources contributed by modules answer as the user types. Up/Down move, Enter opens, Esc
 * closes and gives focus back. Only what the user's roles allow is offered: screen commands exist
 * only while the screen offers them, and module actions are filtered by permission before they
 * reach the palette (AppShell, paletteActions.ts).
 */
export function CommandPalette({
  screens,
  actions,
  screen,
  recent,
  onOpenScreen,
  onRecordAction,
  onClose,
}: {
  screens: PaletteEntry[];
  actions: PaletteEntry[];
  /** The screen on show (its route path), whose commands come first. */
  screen?: string;
  recent: string[];
  onOpenScreen: (path: string) => void;
  /** Runs a record action chosen with Tab: opens the record and runs its form's command for it. */
  onRecordAction?: (start: RecordActionStart) => void;
  onClose: () => void;
}) {
  useOverflowTitles();
  const { t, language } = useI18n();
  const { can, state } = useSession();
  const userId = state.status === "signedIn" ? state.session.user.id : null;
  const [query, setQuery] = useState("");
  const [active, setActive] = useState(0);
  const [remote, setRemote] = useState<Record<string, SourceState>>({});
  const inputRef = useRef<HTMLInputElement>(null);
  const listRef = useRef<HTMLDivElement>(null);
  const listId = useId();
  const sources = useMemo(() => allowed(extensions.palette, can), [can]);
  // '>' at the start asks for commands only, '#' for documents (records) only; Tab on a record
  // lists what can be done with it, and Shift+Tab, Esc or Backspace on an empty field goes back.
  const mode: "all" | "commands" | "documents" = query.startsWith(">") ? "commands" : query.startsWith("#") ? "documents" : "all";
  const [acting, setActingState] = useState<PaletteEntry | null>(null);
  const beforeActing = useRef("");
  const setActing = (entry: PaletteEntry | null) => {
    if (entry) beforeActing.current = query;
    else if (acting) setQuery(beforeActing.current);
    setActingState(entry);
  };
  const trimmed = (mode === "all" ? query : query.slice(1)).trim();
  // Actions offered only in some cases ask once per opening; until they answer they are not shown.
  const [availability, setAvailability] = useState<Record<string, boolean>>({});
  useEffect(() => {
    let current = true;
    for (const action of actions) {
      if (!action.available) continue;
      action.available().then(
        (yes) => current && setAvailability((a) => ({ ...a, [action.id]: yes })),
        () => current && setAvailability((a) => ({ ...a, [action.id]: false })),
      );
    }
    return () => {
      current = false;
    };
    // Once per opening: the actions offered do not change while the palette is open.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const registered = useCommandList();
  // A module action the screen offers itself is listed once, under "On this screen", and that entry
  // is found by the action's texts too: on the companies screen, "print compan" finds the screen's
  // "Print or export the list" through "Print or export the companies list" (critic p02 round 10).
  const here = useMemo(
    () =>
      commandEntries(registered, t, language).map((entry) => {
        const same = actions.filter((a) => a.command && a.command.screen === screen && entry.id === `here:${a.command.id}`);
        return same.length === 0 ? entry : { ...entry, keywords: [...entry.keywords, ...same.flatMap((a) => [a.title, ...a.keywords])] };
      }),
    [registered, t, language, actions, screen],
  );
  // A module action the screen on show offers itself is listed once, under "On this screen".
  const elsewhere = useMemo(
    () =>
      actions.filter(
        (a) => (!a.available || availability[a.id] === true) && !(a.command && a.command.screen === screen && registered.some((c) => c.id === a.command!.id)),
      ),
    [actions, screen, registered, availability],
  );

  // Ask the record sources, debounced; a newer query cancels the older one.
  useEffect(() => {
    const asked = mode === "commands" ? [] : sources.filter((s) => trimmed.length >= s.minLength && (mode === "all" || trimmed.length > 0 || s.minLength === 0));
    setRemote(Object.fromEntries(asked.map((s) => [s.key, { status: "searching", items: [] } as SourceState])));
    if (asked.length === 0) return;
    const controller = new AbortController();
    const timer = window.setTimeout(() => {
      for (const source of asked) {
        source
          .search(trimmed, { language, signal: controller.signal })
          .then((answer) => {
            const { items, total } = Array.isArray(answer) ? { items: answer, total: undefined } : answer;
            if (!controller.signal.aborted)
              setRemote((r) => ({ ...r, [source.key]: { status: "done", items: items.slice(0, shownPerSource), total: total ?? (items.length > shownPerSource ? items.length : undefined) } }));
          })
          .catch(() => {
            if (!controller.signal.aborted) setRemote((r) => ({ ...r, [source.key]: { status: "failed", items: [] } }));
          });
      }
    }, debounceMs);
    return () => {
      controller.abort();
      window.clearTimeout(timer);
    };
  }, [trimmed, sources, language, mode]);

  const sections = useMemo<Section[]>(() => {
    const text = (e: PaletteEntry) => [e.title, ...e.keywords];
    const list: Section[] = [];
    if (acting?.record) {
      const r = acting.record;
      const entries: PaletteEntry[] = [
        { id: `${acting.id}:open`, title: t("shell.palette.record.open", { name: r.title }), keywords: [], icon: "record", path: r.path, run: r.run },
        { id: `${acting.id}:copy`, title: t("shell.palette.record.copy"), keywords: [], icon: "record", run: () => void navigator.clipboard?.writeText(r.title) },
        ...(r.actions ?? []).map((a) => ({ id: `${acting.id}:${a.id}`, title: a.title, keywords: [], icon: "bolt" as IconName, path: a.path, run: a.run })),
        // What the record's own form offers (its history, its files, its module's actions), for this user.
        ...(acting.recordType && onRecordAction
          ? recordActionEntries(acting.recordType, r, can, t, language, onRecordAction, extensions.record, extensions.recordActions, userId).map((e) => ({ ...e, id: `${acting.id}:${e.id}` }))
          : []),
      ];
      return [{ key: "acting", label: r.title, entries: trimmed ? rank(trimmed, entries, text) : entries }];
    }
    if (mode === "documents") {
      // Documents only: the record sources below.
    } else if (mode === "commands") {
      const commands = [...here, ...elsewhere];
      list.push({ key: "commands", label: t("shell.palette.group.commands"), entries: trimmed ? rank(trimmed, commands, text) : commands });
    } else if (!trimmed) {
      list.push({ key: "here", label: t("shell.palette.group.here"), entries: here });
      const recentEntries = recent.map((path) => screens.find((s) => s.path === path)).filter((s): s is PaletteEntry => !!s);
      if (recentEntries.length) list.push({ key: "recent", label: t("shell.palette.group.recent"), entries: recentEntries });
      list.push({ key: "screens", label: t("shell.palette.group.screens"), entries: screens.filter((s) => !recentEntries.includes(s)) });
      list.push({ key: "actions", label: t("shell.palette.group.actions"), entries: elsewhere });
    } else {
      // The group whose best entry matches best comes first ("new" on the users screen: New user
      // under "On this screen"; "users" there: the Users screen); equal matches keep this order.
      const local = [
        { key: "here", label: t("shell.palette.group.here"), entries: rank(trimmed, here, text) },
        { key: "screens", label: t("shell.palette.group.screens"), entries: rank(trimmed, screens, text) },
        { key: "actions", label: t("shell.palette.group.actions"), entries: rank(trimmed, elsewhere, text) },
      ];
      const best = (section: Section) => (section.entries[0] ? score(trimmed, text(section.entries[0])) : 0);
      list.push(...local.map((section, index) => ({ section, index, best: best(section) })).sort((a, b) => b.best - a.best || a.index - b.index).map((s) => s.section));
    }
    for (const source of sources) {
      const state = remote[source.key];
      if (!state) continue;
      list.push({
        key: `source:${source.key}`,
        label: t(source.labelKey),
        status: state.status === "done" ? undefined : state.status,
        entries: [...state.items.map((item) => recordEntry(source, item)), ...showAllEntry(source, state, trimmed, t)],
      });
    }
    return list.filter((s) => s.entries.length > 0 || s.status);
  }, [trimmed, screens, here, elsewhere, recent, sources, remote, t, mode, acting, can, language, onRecordAction, userId]);

  const flat = useMemo(() => sections.flatMap((s) => s.entries), [sections]);
  const searching = sections.some((s) => s.status === "searching");

  useEffect(() => setActive(0), [trimmed, mode, acting]);
  useEffect(() => {
    if (active >= flat.length && flat.length > 0) setActive(flat.length - 1);
  }, [active, flat.length]);
  useEffect(() => {
    listRef.current?.querySelector('[aria-selected="true"]')?.scrollIntoView?.({ block: "nearest" });
  }, [active]);

  function run(entry: PaletteEntry | undefined) {
    if (!entry) return;
    onClose();
    if (entry.path) {
      onOpenScreen(entry.path);
      navigate(entry.path);
    } else if (entry.run) {
      void entry.run();
    }
  }

  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    const last = flat.length - 1;
    switch (event.key) {
      case "ArrowDown":
        event.preventDefault();
        setActive((a) => (a >= last ? 0 : a + 1));
        break;
      case "ArrowUp":
        event.preventDefault();
        setActive((a) => (a <= 0 ? Math.max(0, last) : a - 1));
        break;
      case "PageDown":
        event.preventDefault();
        setActive((a) => Math.min(last, a + 8));
        break;
      case "PageUp":
        event.preventDefault();
        setActive((a) => Math.max(0, a - 8));
        break;
      case "Enter":
        event.preventDefault();
        run(flat[active]);
        break;
      case "Tab":
        // Tab on a record lists its actions; Shift+Tab goes back. Nothing else moves focus out of the field.
        event.preventDefault();
        if (event.shiftKey) setActing(null);
        else if (!acting && flat[active]?.record) {
          setActing(flat[active]!);
          setQuery("");
        }
        break;
      case "Backspace":
        if (acting && query === "") {
          event.preventDefault();
          setActing(null);
        }
        break;
      case "Escape":
        if (acting) {
          event.preventDefault();
          event.stopPropagation();
          setActing(null);
        }
        break;
    }
  }

  const optionId = (index: number) => `${listId}-o${index}`;
  let index = -1;

  return (
    <Dialog title={t("shell.palette.title")} onClose={onClose} className="palette" initialFocus={inputRef} hideTitle>
      <div className="palette-input">
        <Icon name="search" />
        <input
          ref={inputRef}
          type="text"
          role="combobox"
          aria-expanded="true"
          aria-controls={listId}
          aria-autocomplete="list"
          aria-activedescendant={flat.length ? optionId(active) : undefined}
          aria-label={t("shell.palette.title")}
          placeholder={t("shell.palette.placeholder")}
          title={t("shell.palette.placeholder")}
          autoComplete="off"
          spellCheck={false}
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          onKeyDown={onKeyDown}
        />
      </div>
      <div ref={listRef} id={listId} role="listbox" aria-label={t("shell.palette.results")} className="palette-list">
        {sections.map((section) => (
          <div key={section.key} role="group" aria-label={section.label} className="palette-section">
            <div className="palette-section-label" aria-hidden="true">
              {section.label}
              {section.status === "searching" && <span className="muted"> · {t("shell.palette.searching")}</span>}
            </div>
            {section.status === "failed" && (
              <div className="palette-note" role="presentation">
                {t("shell.palette.sourceFailed", { source: section.label })}
              </div>
            )}
            {section.entries.map((entry) => {
              index += 1;
              const i = index;
              return (
                <div
                  key={entry.id}
                  id={optionId(i)}
                  role="option"
                  aria-selected={i === active}
                  className="palette-option"
                  onMouseMove={() => i !== active && setActive(i)}
                  onClick={() => run(entry)}
                >
                  <Icon name={entry.icon} />
                  <span className="palette-option-title" dir={entry.ltr ? "ltr" : undefined}>
                    {entry.title}
                  </span>
                  {entry.subtitle && (
                    <span className="palette-option-subtitle" dir={entry.ltr ? "ltr" : "auto"}>
                      {entry.subtitle}
                    </span>
                  )}
                  {entry.chord && <Keys chord={entry.chord} className="palette-option-keys" />}
                </div>
              );
            })}
          </div>
        ))}
        {flat.length === 0 && !searching && (
          <div className="palette-empty" role="presentation">
            {t("shell.palette.noResults", { query: trimmed })}
          </div>
        )}
      </div>
      <div className="palette-footer" aria-hidden="true">
        <span>
          <Keys chord="ArrowUp" /> <Keys chord="ArrowDown" /> {t("shell.palette.hint.move")}
        </span>
        <span>
          <Keys chord="Enter" /> {t("shell.palette.hint.open")}
        </span>
        <span>
          <Keys chord="Tab" /> {t("shell.palette.hint.actions")}
        </span>
        <span>
          {t("shell.palette.hint.prefixes")}
        </span>
        <span>
          <Keys chord="Escape" /> {t("shell.palette.hint.close")}
        </span>
        <span className="palette-count">{t("shell.palette.count", { count: flat.length })}</span>
      </div>
      <div className="visually-hidden" aria-live="polite">
        {trimmed ? t("shell.palette.count", { count: flat.length }) : ""}
      </div>
    </Dialog>
  );
}

/** "Show all matches" at the end of a source's records, when it matched more than it shows (or
 * does not say how many) and names a screen that lists them all. */
function showAllEntry(source: PaletteSource, state: SourceState, query: string, t: Translate): PaletteEntry[] {
  if (!source.showAll || state.status !== "done" || state.items.length === 0) return [];
  if (state.total !== undefined && state.total <= state.items.length) return [];
  return [
    {
      id: `${source.key}:all`,
      title: state.total === undefined ? t("shell.palette.showAll", { query }) : t("shell.palette.showAllCount", { count: state.total, query }),
      keywords: [],
      icon: "search",
      path: source.showAll(query),
    },
  ];
}

function recordEntry(source: PaletteSource, item: PaletteItem): PaletteEntry {
  return {
    id: `${source.key}:${item.id}`,
    title: item.title,
    subtitle: item.subtitle,
    keywords: [],
    icon: "record",
    path: item.path,
    run: item.run,
    ltr: item.ltr,
    record: item,
    recordType: source.type,
  };
}
