import { useOverflowTitles } from "../overflowTitles";
import { flushSync } from "react-dom";
import { useCallback, useEffect, useId, useLayoutEffect, useMemo, useRef, useState, type CSSProperties, type KeyboardEvent, type ReactNode } from "react";
import { api, ApiError } from "../api";
import { identityScoped } from "../deviceState";
import { allowed, extensions } from "../extensions";
import { requestLeave } from "../forms/leave";
import { recordAddress, recordInAddress, replaceAddress } from "../router";
import type { RecordNavigation } from "../forms/RecordForm";
import { registerDynamicStrings, useI18n } from "../i18n";
import { chordForAria, chordKeys, useCommand, useShortcut } from "../shortcuts";
import { cellText, columnLabel, conditionLabel, formatValue, groupTotal, type Formatters } from "./format";
import {
  byRelevance,
  canMatchAny,
  defaultColumns,
  initialState,
  queryKey,
  queryOf,
  rowsToText,
  searchFromAddress,
  sortText,
  stateFromAddress,
  stateFromView,
  searchEnterWaits,
  stateToAddress,
  toggleSort,
  visibleRange,
  type Condition,
  type ListColumn,
  type ListDefinition,
  type ListGroup,
  type ListState,
  type Row,
  type SavedView,
} from "./model";
import { ColumnChooser, ConfirmDialog, FilterEditor, Popover, SaveViewDialog, ViewsMenu, ViewTabs, type ViewChoice } from "./parts";
import { FilterByFieldContext, FilterByWordContext } from "./filterByField";
import { formFloor, openingShare, readShare, recordShare, shareAfterKey, shareForList, shareFromPointer, shareToFit, splitterWidth, toggledShare, widenChord, writeShare } from "./recordWidth";
import { fitColumns, moreColumnRem, shownColumns } from "./columnFit";
import { useListRows } from "./useListRows";
import "./lists.css";
import "../forms/forms.css";

export type BulkAction = {
  key: string;
  labelKey: string;
  /** Shown only to users holding it (the API enforces it anyway). */
  permission?: string;
  run: (rows: Row[]) => Promise<void> | void;
  /** Act on every row that matches the list's current search and filter (the user chose "select
   * all that match"); the query has no paging. Actions without it act on chosen rows only.
   * Answering false (the user cancelled) keeps the selection as it was. */
  runAll?: (query: URLSearchParams, total: number) => Promise<void | boolean> | void | boolean;
  /** Ask first, in the app's own dialog (in the user's language and direction, keyboard first):
   * plural messages with {count}, for chosen rows and for all that match. Without it the action
   * runs at once. */
  confirm?: { messageKey: string; allMessageKey?: string; danger?: boolean };
};

/** Most rows one copy of "all that match" puts on the clipboard (larger sets are exported). */
export const copyLimit = 5000;

/** What a screen knows about the records a reference column points to: their labels (cells,
 * groups, filter chips) and, for a short set, the choices the column's filter offers. */
export type ReferenceSource = {
  label: (id: string) => string | undefined;
  options?: { value: string; label: string }[];
  /** For a set too large to list: finds records by what the user types; the column's filter is then
   * a picker (keyboard and mouse) instead of a text box. */
  search?: (text: string) => Promise<{ value: string; label: string }[]>;
};

export type ListViewProps = {
  /** Registered list key, for example "identity.users". */
  listKey: string;
  titleKey: string;
  /** Plural message with {count} for the number of matching rows. */
  countKey: string;
  searchPlaceholderKey: string;
  /** Cell renderers for columns that need more than the default format. */
  renderCell?: Partial<Record<string, (row: Row) => ReactNode>>;
  /** Open a record (Enter, double click). Without it a details panel shows every column. */
  onOpen?: (row: Row) => void;
  bulkActions?: BulkAction[];
  /** Screen actions shown in the toolbar (for example "New user"). */
  actions?: ReactNode;
  can?: (permission: string) => boolean;
  /** Show how many rows each built-in view holds on its tab (one small request per view; for lists that are cheap to count). */
  viewCounts?: boolean;
  /** A single click on a row opens it too (screens with a side panel). */
  openOnClick?: boolean;
  /**
   * The screen's own content for the details panel of the open record (?open=id), for example
   * an editor; it gets the record's id. Without it the panel shows every column of the row.
   */
  renderRecord?: (id: string, close: () => void, nav: RecordNavigation) => ReactNode;
  /** The open record's id, when the screen controls it (for example to open a record it just
   * created); onOpenIdChange hears every change the list makes. */
  openId?: string | null;
  onOpenIdChange?: (id: string | null) => void;
  /** Change it to fetch the rows again (after the screen saved a record). */
  reloadKey?: number | string;
  /** Labels (and filter choices) of reference columns, by column key. */
  references?: Partial<Record<string, ReferenceSource>>;
  /** Text columns whose filter lists the values the workspace already holds, to pick one (by column key). */
  filterValues?: Partial<Record<string, () => Promise<string[]>>>;
};

/** Address parameters the list owns; any other parameter belongs to the screen and is kept. */
const listParams = new Set(["view", "q", "search", "filter", "sort", "group", "cols", "open"]);

const rowHeight = 28;
const searchDelay = 150;

/**
 * The list screen every module reuses: quick search as you type, sort and filter from the column
 * headers, grouping with counts and totals, column chooser, built-in, shared and personal views,
 * a virtualised grid over any number of rows with keyboard navigation and selection, bulk
 * actions, and opening a record from the keyboard. The state lives in the address, so a link or a
 * reload opens the same list.
 */
export function ListView(props: ListViewProps) {
  useOverflowTitles();
  const { listKey, titleKey, countKey, searchPlaceholderKey } = props;
  const i18n = useI18n();
  const { t } = i18n;
  const references = props.references;
  // Pick-list values of the filter editor, fetched as the list opens and kept in a ref (no render when they arrive), so the editor shows them in the commit of the click that opens it.
  const valuesKnown = useRef<Record<string, string[]>>({});
  const valueSources = props.filterValues;
  useEffect(() => {
    let live = true;
    for (const [key, load] of Object.entries(valueSources ?? {})) {
      load?.().then(
        (values) => {
          if (live) valuesKnown.current[key] = values;
        },
        () => undefined,
      );
    }
    return () => {
      live = false;
    };
  }, [valueSources]);
  const formatters: Formatters = useMemo(
    () => ({
      t,
      formatDateTime: i18n.formatDateTime,
      formatDate: i18n.format.date,
      formatNumber: i18n.formatNumber,
      formatDecimal: i18n.format.decimal,
      reference: references ? (column: string, value: string) => references[column]?.label(value) : undefined,
    }),
    [t, i18n.formatDateTime, i18n.formatNumber, i18n.format, references],
  );
  const id = "list" + useId().replace(/[^a-zA-Z0-9_-]/g, "");

  const [definition, setDefinition] = useState<ListDefinition | null>(null);
  const [views, setViews] = useState<SavedView[]>([]);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [state, setState] = useState<ListState | null>(null);
  const [baseline, setBaseline] = useState<string>("");
  // The search box works before the definition arrives, so typing right away is never lost.
  const [searchText, setSearchText] = useState(() => searchFromAddress(window.location.search));
  const [appliedSearch, setAppliedSearch] = useState(searchText);
  const [ownOpenId, setOwnOpenId] = useState<string | null>(null);
  const openId = props.openId !== undefined ? props.openId : ownOpenId;
  const onOpenIdChange = props.onOpenIdChange;
  const setOpenId = useCallback(
    (next: string | null) => {
      setOwnOpenId(next);
      onOpenIdChange?.(next);
    },
    [onOpenIdChange],
  );
  const [openRow, setOpenRow] = useState<Row | null>(null);
  const [active, setActive] = useState(0);
  const [selected, setSelected] = useState<Map<string, Row>>(new Map());
  /** Every row that matches the query is selected, not only the loaded ones. */
  const [allMatching, setAllMatching] = useState(false);
  const [anchor, setAnchor] = useState<number | null>(null);
  const [menu, setMenu] = useState<null | { kind: "column"; column: string } | { kind: "filter"; column: string } | { kind: "columns" } | { kind: "views" } | { kind: "save" }>(null);
  const [notice, setNotice] = useState<string | null>(null);
  // The confirmation the app is asking for (a bulk action, deleting a view), if any.
  const [confirming, setConfirming] = useState<{ title: string; message: string; confirmLabel: string; danger?: boolean; run: () => void } | null>(null);
  const [saveError, setSaveError] = useState<string | null>(null);
  const [scrollTop, setScrollTop] = useState(0);
  const [viewport, setViewport] = useState(600);
  const searchRef = useRef<HTMLInputElement>(null);
  const gridRef = useRef<HTMLDivElement>(null);
  const tableRef = useRef<HTMLTableElement>(null);
  const openWhenSingle = useRef(false);
  const pendingOpen = useRef<number | null>(null);

  // Definition and saved views, then the starting state: the address, else the user's default
  // view, else a shared default, else the list's standard state.
  useEffect(() => {
    let cancelled = false;
    Promise.all([
      api<ListDefinition>("GET", `/api/lists/${listKey}/definition`),
      api<{ items: SavedView[] }>("GET", `/api/lists/${listKey}/views`).catch(() => ({ items: [] as SavedView[] })),
    ])
      .then(([loaded, saved]) => {
        if (cancelled) return;
        // The workspace's custom fields are columns too: their labels are the tenant's own words.
        registerDynamicStrings(loaded.strings);
        setDefinition(loaded);
        setViews(saved.items);
        const address = stateFromAddress(window.location.search, loaded);
        let start: ListState;
        if (address.present) {
          start = address.state;
        } else {
          const preferred = saved.items.find((v) => v.isMine && v.isDefault) ?? saved.items.find((v) => v.isShared && v.isDefault);
          start = preferred ? stateFromView(loaded, preferred, `view:${preferred.id}`) : initialState(loaded);
        }
        const typed = searchRef.current?.value ?? "";
        if (typed && !address.present) start = { ...start, search: typed };
        setState(start);
        setSearchText(start.search);
        setAppliedSearch(start.search);
        setBaseline(fingerprint(start));
        setOpenId(recordInAddress() ?? address.open);
      })
      .catch((e: Error) => !cancelled && setLoadError(e.message));
    return () => {
      cancelled = true;
    };
  }, [listKey]);

  // Search as you type, a moment after the last key.
  useEffect(() => {
    if (searchText === appliedSearch) return;
    const timer = window.setTimeout(() => setAppliedSearch(searchText), searchDelay);
    return () => window.clearTimeout(timer);
  }, [searchText, appliedSearch]);

  const current: ListState | null = useMemo(() => (state ? { ...state, search: appliedSearch } : null), [state, appliedSearch]);
  const currentKey = current ? queryKey(current) : null;
  // A stable query object: rebuilt only when the rows it selects change.
  const query = useMemo(() => (current ? queryOf(current) : null), [currentKey]);
  const rows = useListRows(definition?.endpoint ?? null, query, current?.groupBy ?? null);
  const expectedKey = definition && query ? `${definition.endpoint}?${query.toString()}|${current?.groupBy ?? ""}` : null;
  const total = rows.total ?? 0;
  const grouped = Boolean(current?.groupBy);
  /** Best match first: a search without a sort the user chose. Enter in the search box opens the
   * top row, which is marked. */
  const relevance = current ? byRelevance(current) && !current.groupBy && rows.ranked && rows.loadedKey === expectedKey : false;

  // Keep the address in step with the state, keeping parameters the screen owns.
  useEffect(() => {
    if (!current || !definition) return;
    const params = new URLSearchParams(stateToAddress(current, definition, null));
    new URLSearchParams(window.location.search).forEach((value, key) => {
      if (!listParams.has(key)) params.append(key, value);
    });
    // The open record is part of the path (/screen/<id>); the list's state is the query.
    const address = recordAddress(openId, params.toString());
    if (address !== window.location.pathname + window.location.search) window.history.replaceState(null, "", address);
  }, [current, definition, openId]);

  // Start with the cursor in the search box (after the shell has placed focus on the screen, or
  // while focus is still on the menu link that opened it), unless the address opens a record,
  // whose panel takes focus.
  useEffect(() => {
    if (recordInAddress() !== null) return;
    const timer = window.setTimeout(() => {
      const focused = document.activeElement;
      if (!focused || focused === document.body || focused.id === "main" || focused.tagName === "MAIN" || !!focused.closest("nav"))
        searchRef.current?.focus();
    }, 0);
    return () => window.clearTimeout(timer);
  }, []);

  // Grouping shows groups, not rows: nothing stays selected.
  useEffect(() => {
    setSelected(new Map());
    setAllMatching(false);
  }, [current?.groupBy]);

  // "All that match" belongs to one query.
  useEffect(() => {
    setAllMatching(false);
  }, [currentKey]);

  // A new query starts at the top.
  useEffect(() => {
    setActive(0);
    setScrollTop(0);
    setAnchor(null);
    if (gridRef.current) gridRef.current.scrollTop = 0;
  }, [rows.loadedKey]);

  // Enter pressed in the search box before the results arrived: act on them once they are in.
  useEffect(() => {
    if (!openWhenSingle.current || !current || rows.loadedKey === null || rows.loadedKey !== expectedKey) return;
    if (current.search !== searchText) return;
    openWhenSingle.current = false;
    afterSearchEnter();
  });

  // Next or previous record whose row was not loaded yet: open it once it is.
  useEffect(() => {
    const index = pendingOpen.current;
    if (index === null || !rows.rowAt(index)) return;
    pendingOpen.current = null;
    openAt(index);
  });

  // Notices (saved, copied) fade after a few seconds.
  useEffect(() => {
    if (!notice) return;
    const timer = window.setTimeout(() => setNotice(null), 4000);
    return () => window.clearTimeout(timer);
  }, [notice]);

  const range = useMemo(() => visibleRange(scrollTop, viewport, rowHeight, grouped ? 0 : total), [scrollTop, viewport, total, grouped]);
  const { ensure } = rows;
  useEffect(() => {
    if (!grouped) ensure(range.start, range.end);
  }, [range.start, range.end, ensure, grouped, rows.loadedKey]);

  useLayoutEffect(() => {
    const grid = gridRef.current;
    if (!grid) return;
    const measure = () => setViewport(grid.clientHeight > 0 ? grid.clientHeight - rowHeight : 600);
    measure();
    window.addEventListener("resize", measure);
    return () => window.removeEventListener("resize", measure);
  }, [definition]);

  // The record shown in the details panel follows the address (?open=id).
  useEffect(() => {
    if (!openId || props.renderRecord) {
      setOpenRow(null);
      return;
    }
    const loaded = rows.loadedRows().find((r) => r.id === openId);
    if (loaded) {
      setOpenRow(loaded);
    } else if (definition && /^[0-9a-f-]{36}$/i.test(openId)) {
      // A record opened from a link: the list's own endpoint serves one row by id.
      api<Row>("GET", `${definition.endpoint}/${openId}`)
        .then((row) => setOpenRow(row))
        .catch(() => setOpenRow(null));
    }
  }, [openId, rows.version, definition, rows.loadedRows, props.renderRecord]);

  // The screen asks for fresh rows (a record was created, saved or deleted).
  const { reload } = rows;
  const reloadKey = props.reloadKey;
  const lastReloadKey = useRef(reloadKey);
  useEffect(() => {
    if (lastReloadKey.current === reloadKey) return;
    lastReloadKey.current = reloadKey;
    reload();
  }, [reloadKey, reload]);

  const update = useCallback((change: (s: ListState) => ListState) => setState((s) => (s ? change(s) : s)), []);

  // How wide a screen's record form is (recordWidth.ts): the user's choice for this list, else the
  // standard share (less when the list's columns would not fit beside it: openingShare), grown to
  // fit a form whose content is wider than the panel. The share itself is worked out below, once
  // the visible columns are known.
  const bodyRef = useRef<HTMLDivElement>(null);
  const formRef = useRef<HTMLElement>(null);
  const [chosenShare, setChosenShare] = useState<number | null>(() => readShare(listKey));
  // The share the open form's own content needs (0 until it is wider than its panel).
  const [contentShare, setContentShare] = useState<number>(0);
  // The list body's and the list frame's inner widths (0 before layout, and where nothing lays out).
  const [bodyWidth, setBodyWidth] = useState(0);
  const [frameWidth, setFrameWidth] = useState(0);
  // The frame's border and vertical scroll bar, in pixels (its outer less its inner width).
  const [frameChrome, setFrameChrome] = useState(2);
  // Pixels a header needs where its label was cut at the estimated width, per column and label.
  const [headNeeds, setHeadNeeds] = useState<Record<string, number>>({});
  // The rows (their query) the values' needs were measured on (undefined before the first measure).
  const measuredData = useRef<string | null | undefined>(undefined);
  const formOpen = Boolean(props.renderRecord && openId);
  const chooseShare = useCallback(
    (share: number) => {
      setChosenShare(share);
      writeShare(listKey, share);
    },
    [listKey],
  );
  // Measured before the browser paints (a layout effect, and the observers' callbacks re-render at
  // once), so a form that needs more room opens at that width rather than jumping to it a frame
  // later, and a printout taken as the record opens is the settled screen.
  useLayoutEffect(() => {
    if (!formOpen) {
      setContentShare(0);
      return;
    }
    if (chosenShare !== null) return;
    const form = formRef.current;
    const body = bodyRef.current;
    if (!form || !body || typeof ResizeObserver === "undefined") return;
    const needed = (): number | null => {
      if (printing()) return null;
      const overflow = form.scrollWidth - form.clientWidth;
      const panel = form.getBoundingClientRect().width;
      const width = body.getBoundingClientRect().width;
      if (overflow <= 1 || width <= 0) return null;
      return shareToFit(Math.round((panel / width) * 100), panel, overflow, width);
    };
    const grow = (share: number | null) => {
      if (share === null) return;
      contentShares.set(listKey, Math.max(contentShares.get(listKey) ?? 0, share));
      setContentShare((current) => Math.max(current, share));
    };
    const fit = () => {
      const share = needed();
      if (share !== null) flushSync(() => grow(share));
    };
    const resized = new ResizeObserver(fit);
    resized.observe(form);
    const changed = new MutationObserver(fit);
    changed.observe(form, { childList: true, subtree: true });
    // A record of this list needed more room before: open at it, rather than at the narrower share
    // while the record loads and then widening once its form is drawn.
    grow(contentShares.get(listKey) ?? null);
    grow(needed());
    return () => {
      resized.disconnect();
      changed.disconnect();
    };
  }, [formOpen, openId, chosenShare, listKey]);

  // The widths the list lays its columns out in: the body (list and record side by side) and the
  // frame the rows scroll in (its inner width, without a vertical scroll bar).
  useLayoutEffect(() => {
    const body = bodyRef.current;
    const frame = gridRef.current;
    if (!body || !frame || typeof ResizeObserver === "undefined") return;
    const measure = () => {
      if (printing()) return;
      setBodyWidth(Math.round(body.getBoundingClientRect().width));
      setFrameWidth(frame.clientWidth);
      if (frame.offsetWidth > 0) setFrameChrome(frame.offsetWidth - frame.clientWidth);
    };
    // A change of size (the record's form widening to fit its content, a scroll bar appearing) is
    // laid out again before the browser paints, so no frame shows the old columns past the edge.
    const resized = new ResizeObserver(() => flushSync(measure));
    resized.observe(body);
    resized.observe(frame);
    measure();
    return () => resized.disconnect();
  }, [definition]);

  // A header whose label is cut at its column's minimum asks for the room it lacks, once per label
  // (critic p03 rounds 9 to 13: "Langu…" at 1366px with a record open, where the estimate of a
  // label's width was a few pixels short of the rendered text, its column menu and padding).
  // Measured on the rendered header, so the font, the language and a sort mark are all counted;
  // a label longer than a header's widest minimum (16rem) is still cut and keeps its title.
  const [fontsLoaded, setFontsLoaded] = useState(0);
  useEffect(() => {
    const fonts = typeof document === "undefined" ? undefined : document.fonts;
    if (!fonts?.addEventListener) return;
    const loaded = () => setFontsLoaded((n) => n + 1);
    fonts.addEventListener("loadingdone", loaded);
    return () => fonts.removeEventListener("loadingdone", loaded);
  }, []);
  useLayoutEffect(() => {
    const table = tableRef.current;
    if (!table || printing()) return;
    // The frame's inner width changes without a resize when its vertical scroll bar comes or goes
    // (rows loaded, a search): the scroll bar's room is taken from the columns, so the columns are fitted
    // to the width the rows really have (critic p18 round 9: the users list was laid out 16px wider
    // than its frame at 1366x900, the width of the scroll bar).
    const inner = gridRef.current?.clientWidth ?? 0;
    if (inner > 0 && inner !== frameWidth) {
      setFrameWidth(inner);
      const outer = gridRef.current?.offsetWidth ?? 0;
      if (outer > 0) setFrameChrome(outer - inner);
    }
    const rem = rootFontPixels();
    const found: [string, number][] = [];
    for (const th of table.querySelectorAll<HTMLElement>("tr.list-header > th[data-column]")) {
      const label = th.querySelector<HTMLElement>(".list-sort-label, .list-headlabel");
      if (!label) continue;
      const short = label.scrollWidth - label.clientWidth;
      if (short <= 0) continue;
      found.push([headNeedKey(th.dataset.column ?? "", label.textContent ?? ""), Math.min(16 * rem, Math.ceil(th.getBoundingClientRect().width + short + 1))]);
    }
    // A value of a fixed shape (a date, a time, an amount) is never cut: its column takes the room
    // the widest one on screen needs (critic p04 round 10: the Arabic sign-in dates read "…1:43 ,2026/10/22").
    // Free text (names, e-mails, organisations, a user's roles) takes the same room up to 40rem, as seen so far on this
    // list (critic p18 round 6: cut e-mails and Arabic organisation names); beyond that it is cut at
    // its own end with an ellipsis and a title.
    //
    // Three needs are kept per column: what the rows in view and the few just below them ask
    // (nearRows); what every row drawn so far asks (the ten drawn past the frame's edge too, which
    // includes the first); and the most a value could use (every value of a list cell, up to 40rem of
    // text). fitColumns keeps every drawn row's values whole always, and gives the guesses and the
    // counted values of a list cell what room is left: no row the list has drawn is cut, and where the
    // drawn rows need more than the frame, the list scrolls sideways (integration of p18 round 10: a row
    // drawn below the frame that gave way when the frame was short was cut, the Arabic audit log at
    // 1440px). A value longer than 40rem is cut whatever its column's width, so it never asks to be
    // kept whole.
    //
    // A list of values (ValueList: a user's roles) is never cut: it shows the values that fit whole
    // and counts the others, and says what it needs to show them all (data-need) and at the least,
    // its first value and the count (data-need-least).
    const frame = gridRef.current?.getBoundingClientRect();
    for (const td of table.querySelectorAll<HTMLElement>("tr.list-row > td[data-fit]")) {
      const box = td.getBoundingClientRect();
      const listed = td.querySelector<HTMLElement>(".list-values");
      // The cell's own border and padding around its value: the 40rem cap is on the value, with
      // this on top (round 27: the cap is on the text, not the cell).
      const style = getComputedStyle(td);
      const pixels = (value: string) => Number(value.replace(/px$/, "")) || 0;
      const chrome = Math.max(0, box.width - td.clientWidth) + pixels(style.paddingInlineStart) + pixels(style.paddingInlineEnd);
      const cap = Math.ceil(40 * rem + chrome + 1);
      let full: number;
      let least: number;
      if (listed) {
        // Measured once it has worked out what it needs (its own layout effect, then this one again).
        if (!listed.dataset.need || !listed.dataset.needLeast) continue;
        full = Math.ceil(Number(listed.dataset.need) + chrome + 1);
        least = Math.ceil(Number(listed.dataset.needLeast) + chrome + 1);
        if (!(full > box.width + 0.5) && !(least > box.width + 0.5)) continue;
      } else {
        // The cut may be the cell's own text or the text box inside it (a span, a link).
        let short = td.scrollWidth - td.clientWidth;
        for (const inner of td.querySelectorAll<HTMLElement>("span, a")) short = Math.max(short, inner.scrollWidth - inner.clientWidth);
        if (short <= 0) continue;
        full = least = Math.ceil(box.width + short + 1);
      }
      const column = td.dataset.fit ?? "";
      found.push([valueNeedKey(column, i18n.language), Math.min(cap, full)]);
      if (least <= cap) found.push([drawnNeedKey(column, i18n.language), least]);
      const near = !frame || frame.height === 0 || (box.bottom > frame.top + 1 && box.top < frame.bottom + nearRows * rowHeight - 1);
      if (near && least <= cap) found.push([viewNeedKey(column, i18n.language), least]);
    }
    // Other rows (a new search, filter or sort) ask afresh: a column gives back the room the rows it
    // showed before needed and the rows now on show do not (the header's needs stay).
    const dataKey = rows.loadedKey;
    const fresh = dataKey !== measuredData.current && measuredData.current !== undefined;
    measuredData.current = dataKey;
    if (found.length === 0 && !fresh) return;
    setHeadNeeds((needs) => {
      const base = fresh ? Object.fromEntries(Object.entries(needs).filter(([key]) => !isValueNeedKey(key))) : needs;
      // Every cut row asks: the widest ask of a column is the one kept (not the last row's).
      const widest: Record<string, number> = {};
      for (const [key, need] of found) if (need > (base[key] ?? 0) && need > (widest[key] ?? 0)) widest[key] = need;
      return Object.keys(widest).length ? { ...base, ...widest } : fresh ? base : needs;
    });
  }, [definition, state?.columns, state?.sort, state?.search, state?.conditions, i18n.language, i18n.numerals, frameWidth, openId, openRow, fontsLoaded, rows.version, rows.loadedKey, headNeeds, range.start, range.end]);

  // Escape closes the open record wherever the focus is on the screen: a record opened from its
  // address or from the command palette leaves the focus on the page, not in the list or the
  // form. The form, the search box, menus and dialogs handle their own Escape first.
  const closeRef = useRef<() => void>(() => undefined);
  const anyRecordOpen = props.renderRecord ? Boolean(openId) : Boolean(openRow);
  useEffect(() => {
    if (!anyRecordOpen) return;
    const onKey = (event: globalThis.KeyboardEvent) => {
      if (event.key !== "Escape" || event.defaultPrevented) return;
      const focus = document.activeElement;
      if (document.querySelector("dialog[open], [role=dialog]") || focus?.closest("[role=menu], [role=listbox], [role=dialog], .popover")) return;
      event.preventDefault();
      closeRef.current();
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [anyRecordOpen]);

  // The list's own controls, offered in the command palette as well ("On this screen").
  useCommand({
    id: "lists.search",
    labelKey: "lists.command.search",
    keywordsKey: "lists.command.searchKeywords",
    groupKey: "lists.shortcut.group",
    run: () => {
      searchRef.current?.focus();
      searchRef.current?.select();
    },
  });
  useCommand({
    id: "lists.columns",
    labelKey: "lists.command.columns",
    groupKey: "lists.shortcut.group",
    enabled: Boolean(definition && current),
    run: () => setMenu({ kind: "columns" }),
  });
  useCommand({
    id: "lists.views",
    labelKey: "lists.command.views",
    keywordsKey: "lists.command.viewsKeywords",
    groupKey: "lists.shortcut.group",
    enabled: Boolean(definition && current),
    run: () => setMenu({ kind: "views" }),
  });

  // Counts for the view tabs: the rows each built-in view holds, one page of one row each.
  const [viewCounts, setViewCounts] = useState<Record<string, number | null>>({});
  const countedFor = useRef<string | null>(null);
  useEffect(() => {
    if (!props.viewCounts || !definition || definition.presets.length === 0 || countedFor.current === definition.key) return;
    countedFor.current = definition.key;
    const asks: [string, string | null][] = [["", null], ...definition.presets.map((p) => [`preset:${p.key}`, p.filter] as [string, string | null])];
    for (const [id, filter] of asks) {
      const params = new URLSearchParams({ take: "1" });
      if (filter) params.set("filter", filter);
      api<{ total: number }>("GET", `${definition.endpoint}?${params}`)
        .then((page) => setViewCounts((c) => ({ ...c, [id]: page.total })))
        .catch(() => setViewCounts((c) => ({ ...c, [id]: null })));
    }
  }, [props.viewCounts, definition]);

  // Widths the person dragged (or set with the arrow keys on a column's edge), in pixels, for this screen's visit.
  const [resized, setResized] = useState<Record<string, number>>({});
  if (loadError) {
    return (
      <section className="list-screen">
        <h1>{t(titleKey)}</h1>
        <div className="alert" role="alert">
          {t("lists.error", { message: loadError })}
        </div>
      </section>
    );
  }

  const column = (key: string): ListColumn | undefined => definition?.columns.find((c) => c.key === key);
  const visible = (current?.columns ?? []).map(column).filter((c): c is ListColumn => Boolean(c));
  const modified = current ? fingerprint(current) !== baseline : false;
  const selectedView = current?.view?.startsWith("view:") ? views.find((v) => `view:${v.id}` === current.view) : undefined;
  const canChange = selectedView ? selectedView.isMine || (selectedView.isShared && Boolean(definition?.canShare)) : false;

  const recordOpen = props.renderRecord ? Boolean(openId) : Boolean(openRow);

  // Column widths in pixels: each column's minimum (its type's, or its header's: the estimate, or
  // what the header was measured to need) at the document's rem.
  const rem = rootFontPixels();
  const columnMinimum = (c: ListColumn) => {
    const label = t(c.labelKey);
    // A choice column is as wide as its longest choice ("Ras Al Khaimah", "Umm Al Quwain"): the
    // values are known in advance, so no row ever shows one cut.
    const choiceRoom = c.type === "choice" && !recordOpen ? Math.min(16, Math.max(0, ...c.choices.map((ch) => [...t(ch.labelKey)].length)) * 0.56 + 1.75) : 0;
    return Math.max(minimumWidth(c, label), choiceRoom, Math.max(headNeeds[headNeedKey(c.key, label)] ?? 0, fixedShape(c.type) || !recordOpen ? headNeeds[valueNeedKey(c.key, i18n.language)] ?? 0 : 0) / rem);
  };
  const minimums = visible.map(columnMinimum);
  // A column's type minimum (10rem for text, 6.5rem for a number) is a guess made before anything
  // is measured. Where the guesses together are wider than the frame, the list would scroll
  // sideways while a column holding one digit kept 8rem (critic p18 round 7: four Arabic settings
  // lists and two English ones scrolled sideways at 1366px, and Document numbering's last column
  // was cut by the frame). Then each column gives up the part of its guess its header and its
  // values do not need, evenly, until the columns fit the frame. A value cut by that is measured
  // (the effect above) and its column asks for exactly the room it lacks, so nothing stays cut.
  const fittedMinimums = recordOpen
    ? minimums
    : fitColumns(minimums, visible.map(tightMinimum), frameWidth > 0 ? frameWidth / rem - selectColumnRem : 0, visible.map(drawnMinimum));
  const fittedMinimum = (c: ListColumn) => {
    const i = visible.indexOf(c);
    return i >= 0 ? fittedMinimums[i]! : columnMinimum(c);
  };
  /** What a column cannot give up: its header and the values measured on screen. The header's room
   * is estimated low here (about 0.45rem a character, the column menu and padding) because a header
   * cut at that width is measured and asks for what it lacks (the effect above); never less than 3rem. */
  function tightMinimum(c: ListColumn): number {
    const label = t(c.labelKey);
    return Math.max(3, [...label].length * 0.45 + 2, (headNeeds[headNeedKey(c.key, label)] ?? 0) / rem, (headNeeds[viewNeedKey(c.key, i18n.language)] ?? 0) / rem);
  }
  /** What every row drawn needs whole (those just past the frame's edge too): kept before any guess. */
  function drawnMinimum(c: ListColumn): number {
    return Math.max(tightMinimum(c), (headNeeds[drawnNeedKey(c.key, i18n.language)] ?? 0) / rem);
  }
  // What the list needs to show every visible column whole: the selection column, the columns and
  // the frame's border and vertical scroll bar.
  const listNeed = (selectColumnRem + minimums.reduce((sum, m) => sum + m, 0)) * rem + frameChrome;
  const formShare = chosenShare ?? Math.max(openingShare(bodyWidth, listNeed), contentShare);
  // While a record is open the list shows the columns that fit whole and names the rest (columnFit.ts).
  const shownCount = recordOpen && !grouped
    ? shownColumns(minimums.map((m) => m * rem), frameWidth, selectColumnRem * rem, moreColumnRem * rem)
    : visible.length;
  const shown = visible.slice(0, shownCount);
  const waiting = visible.slice(shownCount);
  const waitingLabel = waiting.length
    ? t("lists.columns.waiting", { count: waiting.length, columns: waiting.map((c) => t(c.labelKey)).join(t("lists.columns.separator")) })
    : "";
  // The marker gives the list room when narrowing the form shows more of its columns: the share
  // that leaves the list every column, or the narrowest form.
  const roomShare = (() => {
    if (!formOpen || !(bodyWidth > 0) || waiting.length === 0) return null;
    const share = shareForList(bodyWidth, listNeed);
    if (share >= formShare) return null;
    const form = Math.max(Math.min(formFloor, bodyWidth / 2), (share / 100) * bodyWidth);
    const frame = bodyWidth - form - splitterWidth - frameChrome;
    return shownColumns(minimums.map((m) => m * rem), frame, selectColumnRem * rem, moreColumnRem * rem) > shownCount ? share : null;
  })();

  function open(row: Row) {
    const go = () => {
      if (props.onOpen) {
        props.onOpen(row);
        return;
      }
      setOpenRow(row);
      setOpenId(row.id);
    };
    // Another record replaces the open one only once its unsaved changes are saved or given up.
    if (openId && row.id !== openId) requestLeave(go);
    else go();
  }

  /** Close the open record. `asked`: its form already dealt with unsaved changes. */
  function closeRecord(asked = false) {
    const go = () => {
      setOpenId(null);
      setOpenRow(null);
      // The address says so at once: the list keeps its address in step only once its definition
      // has arrived, and a record closed before then (Escape right after the palette opened it, on
      // a busy machine) was opened again from the address when the definition came.
      replaceAddress(recordAddress(null, window.location.search));
      tableRef.current?.focus();
    };
    if (asked) go();
    else requestLeave(go);
  }

  closeRef.current = closeRecord;

  /** "List the records that hold this value of this field" from the open record's form: the field
   * becomes a column, the list is filtered by it, and the form is closed. */
  function filterByField(column: string, value: string) {
    const type = definition?.columns.find((c) => c.key === column)?.type;
    const typed = type === "number" ? Number(value) : type === "boolean" ? value === "true" : value;
    update((s) => ({
      ...s,
      search: "",
      baseFilter: null,
      match: undefined,
      view: null,
      conditions: [{ column, op: "eq", values: [typed] }],
      columns: s.columns.includes(column) ? s.columns : [...s.columns, column],
    }));
    closeRecord();
  }

  /** A word in a cell was chosen: the list is filtered to the rows whose column contains it (the column's own earlier condition is replaced). */
  function filterByWord(column: string, word: string) {
    update((s) => ({ ...s, groupBy: null, search: "", conditions: [...s.conditions.filter((c) => c.column !== column), { column, op: "contains", values: [word] }] }));
  }

  /** Open the record at a position of the list (next and previous from the record's form). */
  function openAt(index: number) {
    const row = rows.rowAt(index);
    if (!row) {
      pendingOpen.current = index;
      rows.ensure(index, index + 1);
      return;
    }
    const go = () => {
      setActive(index);
      scrollToRow(index);
      if (props.onOpen) props.onOpen(row);
      else {
        setOpenRow(row);
        setOpenId(row.id);
      }
    };
    if (openId && row.id !== openId) requestLeave(go);
    else go();
  }

  /** Where the open record sits in the list, for its form's previous and next. */
  function recordNavigation(): RecordNavigation {
    if (!openId || grouped) return {};
    const index = rows.indexOf(openId);
    if (index < 0) return {};
    return {
      position: index + 1,
      total,
      previous: index > 0 ? () => openAt(index - 1) : undefined,
      next: index < total - 1 ? () => openAt(index + 1) : undefined,
    };
  }

  function afterSearchEnter() {
    // The single result, or the best match of a search in relevance order, opens at once.
    if (!grouped && (rows.total === 1 || (relevance && (rows.total ?? 0) > 0))) {
      const top = rows.rowAt(0);
      if (top) {
        open(top);
        return;
      }
    }
    focusGrid(0);
  }

  function focusGrid(index: number) {
    setActive(Math.max(0, Math.min(index, Math.max(0, (grouped ? (rows.groups?.length ?? 0) : total) - 1))));
    tableRef.current?.focus();
  }

  function scrollToRow(index: number) {
    const grid = gridRef.current;
    if (!grid) return;
    const top = index * rowHeight;
    const bottom = top + rowHeight;
    if (top < grid.scrollTop) grid.scrollTop = top;
    else if (bottom > grid.scrollTop + viewport) grid.scrollTop = bottom - viewport;
    setScrollTop(grid.scrollTop);
  }

  function moveTo(index: number, extend: boolean) {
    const count = grouped ? (rows.groups?.length ?? 0) : total;
    if (count === 0) return;
    const next = Math.max(0, Math.min(count - 1, index));
    setActive(next);
    scrollToRow(next);
    if (extend && !grouped) {
      const from = anchor ?? active;
      setAnchor(from);
      const lo = Math.min(from, next);
      const hi = Math.max(from, next);
      const map = new Map(selected);
      for (let i = lo; i <= hi; i++) {
        const row = rows.rowAt(i);
        if (row) map.set(row.id, row);
      }
      setSelected(map);
    } else if (!extend) {
      setAnchor(null);
    }
  }

  function clearSelection() {
    setSelected(new Map());
    setAllMatching(false);
  }

  /** Every row of the current query, page by page (at most limit rows). */
  async function matchingRows(limit: number): Promise<Row[]> {
    if (!definition || !query) return [];
    const found: Row[] = [];
    let after: string | null = null;
    do {
      const params = new URLSearchParams(query);
      params.set("take", String(Math.min(definition.maxTake, limit - found.length)));
      if (after) params.set("after", after);
      const page: { items: Row[]; next: string | null } = await api("GET", `${definition.endpoint}?${params}`);
      found.push(...page.items);
      after = page.next;
    } while (after && found.length < limit);
    return found;
  }

  function toggleSelected(row: Row) {
    setAllMatching(false);
    const map = new Map(selected);
    if (map.has(row.id)) map.delete(row.id);
    else map.set(row.id, row);
    setSelected(map);
  }

  function drill(group: ListGroup) {
    if (!current?.groupBy) return;
    const key = current.groupBy;
    const condition: Condition = group.key === null ? { column: key, op: "isNull", values: [] } : { column: key, op: "eq", values: [group.key] };
    update((s) => ({ ...s, groupBy: null, conditions: [...s.conditions.filter((c) => c.column !== key), condition] }));
  }

  function onGridKey(event: KeyboardEvent<HTMLTableElement>) {
    // Keys pressed on a control inside the grid (a column header's sort or menu button, a filter
    // editor) belong to that control: Enter and Space press it, arrows move within it.
    if (event.target !== event.currentTarget) return;
    // Alt with a key is an application shortcut (Alt+PageDown and Alt+PageUp move the open record
    // to the next or previous one), never a move in the grid: leave it to the shortcuts.
    if (event.altKey) return;
    const page = Math.max(1, Math.floor(viewport / rowHeight) - 1);
    const count = grouped ? (rows.groups?.length ?? 0) : total;
    switch (event.key) {
      case "ArrowDown":
        moveTo(active + 1, event.shiftKey);
        break;
      case "ArrowUp":
        if (active === 0 && !event.shiftKey) {
          searchRef.current?.focus();
          break;
        }
        moveTo(active - 1, event.shiftKey);
        break;
      case "PageDown":
        moveTo(active + page, event.shiftKey);
        break;
      case "PageUp":
        moveTo(active - page, event.shiftKey);
        break;
      case "Home":
        moveTo(0, event.shiftKey);
        break;
      case "End":
        moveTo(count - 1, event.shiftKey);
        break;
      case "Enter": {
        if (grouped) {
          const group = rows.groups?.[active];
          if (group) drill(group);
        } else {
          const row = rows.rowAt(active);
          if (row) open(row);
        }
        break;
      }
      case " ": {
        const row = grouped ? undefined : rows.rowAt(active);
        if (row) toggleSelected(row);
        break;
      }
      case "Escape":
        if (recordOpen) closeRecord();
        else if (selected.size > 0) clearSelection();
        else searchRef.current?.focus();
        break;
      case "a":
      case "A": {
        if (!(event.ctrlKey || event.metaKey) || grouped) return;
        // Ctrl+A selects the loaded rows; again, every row that matches.
        const loaded = rows.loadedRows();
        if (selected.size >= loaded.length && loaded.length > 0 && total > loaded.length) setAllMatching(true);
        else setSelected(new Map(loaded.map((r) => [r.id, r])));
        break;
      }
      case "/":
        searchRef.current?.focus();
        searchRef.current?.select();
        break;
      default:
        return;
    }
    event.preventDefault();
  }

  function onSearchKey(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === "Enter") {
      event.preventDefault();
      // The rows on screen may still be the previous query's: the search was applied a moment
      // ago and its request has not started yet (the render is in, its effects are not), so
      // `loading` is still false. Wait for this query's own first page in that case too.
      if (searchEnterWaits({ searchText, appliedSearch, loading: rows.loading, loadedKey: rows.loadedKey, expectedKey })) {
        openWhenSingle.current = true;
        setAppliedSearch(searchText);
      } else {
        afterSearchEnter();
      }
    } else if (event.key === "ArrowDown") {
      event.preventDefault();
      focusGrid(0);
    } else if (event.key === "/" && !event.ctrlKey && !event.altKey && !event.metaKey && searchKeyIsGoTo(event.currentTarget)) {
      // The status bar's "/ search" already holds: the cursor is in the search box, so the key
      // keeps it there instead of starting the search with a "/" (critic p03 round 13: after G U a
      // user typed "/" and then an e-mail, and nothing matched "/accountant…").
      event.preventDefault();
      event.currentTarget.select();
    } else if (event.key === "Escape" && recordOpen) {
      event.preventDefault();
      closeRecord();
    } else if (event.key === "Escape" && searchText) {
      event.preventDefault();
      setSearchText("");
      setAppliedSearch("");
    }
  }

  async function copySelected() {
    if (!definition) return;
    let list = [...selected.values()];
    if (allMatching) {
      try {
        list = await matchingRows(copyLimit);
      } catch (e) {
        setNotice((e as Error).message);
        return;
      }
    }
    const keys = visible.map((c) => c.key);
    const text = rowsToText(list, keys, visible.map((c) => t(c.labelKey)), (row, key) => cellText(definition, row, key, formatters));
    try {
      await navigator.clipboard.writeText(text);
    } catch {
      // Clipboard refused (insecure context): nothing else to do; the rows stay selected.
    }
    setNotice(allMatching && total > list.length ? t("lists.bulk.copiedSome", { count: list.length, total }) : t("lists.bulk.copied", { count: list.length }));
  }

  async function saveView(name: string, shared: boolean, isDefault: boolean) {
    if (!current || !definition) return;
    try {
      const saved = await api<SavedView>("POST", `/api/lists/${listKey}/${shared ? "shared-views" : "views"}`, viewBody(current, name, isDefault));
      const refreshed = await api<{ items: SavedView[] }>("GET", `/api/lists/${listKey}/views`);
      setViews(refreshed.items);
      const next = { ...current, view: `view:${saved.id}` };
      setState(next);
      setBaseline(fingerprint(next));
      setMenu(null);
      setSaveError(null);
      setNotice(t("lists.views.saved"));
    } catch (e) {
      setSaveError(e instanceof ApiError ? (Object.values(e.fieldErrors)[0]?.[0]?.message ?? e.message) : (e as Error).message);
    }
  }

  async function updateView() {
    if (!current || !selectedView) return;
    const path = `/api/lists/${listKey}/${selectedView.isShared ? "shared-views" : "views"}/${selectedView.id}`;
    try {
      const saved = await api<SavedView>("PUT", path, { ...viewBody(current, selectedView.name, selectedView.isDefault), version: selectedView.version });
      setViews((list) => list.map((v) => (v.id === saved.id ? saved : v)));
      setBaseline(fingerprint(current));
      setNotice(t("lists.views.saved"));
    } catch (e) {
      setNotice((e as Error).message);
    }
  }

  function deleteView() {
    if (!selectedView || !definition) return;
    setConfirming({
      title: t("lists.views.delete"),
      message: t("lists.views.deleteConfirm", { name: selectedView.name }),
      confirmLabel: t("lists.views.delete"),
      danger: true,
      run: () => void deleteViewConfirmed(),
    });
  }

  async function deleteViewConfirmed() {
    if (!selectedView || !definition) return;
    try {
      await api<void>("DELETE", `/api/lists/${listKey}/${selectedView.isShared ? "shared-views" : "views"}/${selectedView.id}`);
      setViews((list) => list.filter((v) => v.id !== selectedView.id));
      pickView(null);
      setNotice(t("lists.views.deleted"));
    } catch (e) {
      setNotice((e as Error).message);
    }
  }

  function pickView(choice: string | null) {
    if (!definition) return;
    let next: ListState;
    if (choice === null) {
      next = initialState(definition);
    } else if (choice.startsWith("preset:")) {
      const preset = definition.presets.find((p) => `preset:${p.key}` === choice);
      next = preset ? stateFromView(definition, preset, choice) : initialState(definition);
    } else {
      const view = views.find((v) => `view:${v.id}` === choice);
      next = view ? stateFromView(definition, view, choice) : initialState(definition);
    }
    setState(next);
    setSearchText(next.search);
    setAppliedSearch(next.search);
    setBaseline(fingerprint(next));
    setSelected(new Map());
  }

  const viewChoices: ViewChoice[] = definition
    ? [
        ...definition.presets.map((p) => ({ id: `preset:${p.key}`, label: t(p.labelKey), group: "builtIn" as const, isDefault: false })),
        ...views.filter((v) => v.isShared).map((v) => ({ id: `view:${v.id}`, label: v.name, group: "shared" as const, isDefault: v.isDefault })),
        ...views.filter((v) => v.isMine).map((v) => ({ id: `view:${v.id}`, label: v.name, group: "mine" as const, isDefault: v.isDefault })),
      ]
    : [];
  const viewName = current?.view ? (viewChoices.find((c) => c.id === current.view)?.label ?? t("lists.views.standard")) : t("lists.views.standard");

  const columnSize = (c: ListColumn): string => (resized[c.key] ? `${resized[c.key]! / rem}rem` : `minmax(${fittedMinimum(c)}rem, ${columnWidth(c).share}fr)`);
  const columnsTemplate = `${selectColumnRem}rem ${shown.map(columnSize).join(" ")}${waiting.length ? ` ${moreColumnRem}rem` : ""}`;
  // Every row and the header share one width (the columns' minimums, or the grid's when wider),
  // so a long value in one row never widens that row's columns: cells cut long text instead.
  const rowMinWidth = `${selectColumnRem + shown.reduce((sum, c) => sum + (resized[c.key] ? resized[c.key]! / rem : fittedMinimum(c)), 0) + (waiting.length ? moreColumnRem : 0)}rem`;
  // On paper the columns share the page's width by their shares alone, with no selection column
  // and no minimum, and long values wrap (lists.css, @media print): an A4 page is narrower than the
  // columns' screen minimums, and the last column (Roles, in Arabic the leftmost) fell off the page
  // (critic p04 round 11). Every visible column prints, those waiting beside an open record too
  // (they are in the row, hidden on screen only), and the marker does not.
  const printColumns = visible.map((c) => `minmax(0, ${columnWidth(c).share}fr)`).join(" ");
  const allowedBulk = (props.bulkActions ?? []).filter((a) => !a.permission || (props.can ? props.can(a.permission) : true));
  const selectionLabel = allMatching ? t("lists.selection.allSelected", { count: total }) : t("lists.selection.count", { count: selected.size });
  const groups = rows.groups ?? [];
  const totalsColumns = (definition?.columns ?? []).filter((c) => c.aggregate);
  const activeRowId = grouped ? `${id}-group-${active}` : `${id}-row-${active}`;
  const listName = t(titleKey);

  const rowsToRender: ReactNode[] = [];
  if (!grouped && definition) {
    for (let index = range.start; index < range.end; index++) {
      const row = rows.rowAt(index);
      const isSelected = row ? selected.has(row.id) : false;
      rowsToRender.push(
        <tr
          key={row?.id ?? `pending-${index}`}
          id={`${id}-row-${index}`}
          role="row"
          aria-rowindex={index + 2}
          aria-selected={isSelected}
          className={`list-row${index === active ? " is-active" : ""}${isSelected ? " is-selected" : ""}${relevance && index === 0 ? " is-tophit" : ""}`}
          style={{ transform: `translateY(${index * rowHeight}px)`, gridTemplateColumns: columnsTemplate, minWidth: rowMinWidth, "--list-print-columns": printColumns } as CSSProperties}
          onMouseDown={() => setActive(index)}
          onClick={(e) => {
            if (props.openOnClick && row && !(e.target instanceof HTMLInputElement)) open(row);
          }}
          onDoubleClick={() => row && open(row)}
        >
          <td role="gridcell" className="list-cell list-select">
            {row && (
              <input
                type="checkbox"
                tabIndex={-1}
                aria-label={t("lists.selection.row")}
                checked={isSelected}
                onMouseDown={(e) => {
                  // The grid keeps the keyboard: clicking a box does not move focus into it.
                  e.preventDefault();
                  tableRef.current?.focus();
                }}
                onChange={() => toggleSelected(row)}
              />
            )}
          </td>
          {visible.map((c, position) => (
            <td key={c.key} role="gridcell" data-fit={fixedShape(c.type) || (freeText(c.type) && !recordOpen) ? c.key : undefined} className={`list-cell type-${c.type}${position >= shownCount ? " is-waiting" : ""}`} dir={c.type === "reference" && !references?.[c.key] ? "auto" : undefined}>
              {row ? textBox(c, props.renderCell?.[c.key]?.(row) ?? formatValue(c, row[c.key], formatters)) : index === range.start ? t("lists.loading") : ""}
            </td>
          ))}
          {waiting.length > 0 && <td role="gridcell" className="list-cell list-more" />}
        </tr>,
      );
    }
  }

  return (
    <FilterByWordContext.Provider value={filterByWord}>
    <section className="list-screen" aria-busy={rows.loading || rows.loadedKey !== expectedKey || searchText !== appliedSearch}>
      <div className="list-toolbar screen-header">
        <h1>{t(titleKey)}</h1>
        <div className="list-search">
          <input
            ref={searchRef}
            type="search"
            className="search"
            value={searchText}
            onChange={(e) => setSearchText(e.target.value)}
            onKeyDown={onSearchKey}
            placeholder={t(searchPlaceholderKey)}
            aria-label={t(searchPlaceholderKey)}
            aria-describedby={`${id}-search-hint`}
            aria-controls={`${id}-grid`}
            autoComplete="off"
            spellCheck={false}
          />
          <span id={`${id}-search-hint`} className="visually-hidden">
            {t("lists.search.hint")}
          </span>
        </div>
        <span className="muted list-count" aria-live="polite">
          {rows.total !== null && t(countKey, { count: rows.total })}
        </span>
        {relevance && rows.total !== null && rows.total > 0 && <span className="muted list-relevance">{t("lists.sort.relevance")}</span>}
        <div className="list-toolbar-end">
          <div className="list-anchor">
            <button type="button" className="button" aria-haspopup="menu" aria-expanded={menu?.kind === "views"} onClick={() => setMenu(menu?.kind === "views" ? null : { kind: "views" })}>
              {t("lists.views.current", { name: viewName })}
              {modified && <span className="list-modified"> · {t("lists.views.modified")}</span>}
            </button>
            {menu?.kind === "views" && (
              <ViewsMenu
                choices={viewChoices}
                current={current?.view ?? null}
                modified={modified}
                canUpdate={canChange}
                canDelete={canChange}
                onPick={pickView}
                onSaveAs={() => {
                  setSaveError(null);
                  setMenu({ kind: "save" });
                }}
                onUpdate={() => void updateView()}
                onDelete={() => void deleteView()}
                onClose={() => setMenu((m) => (m?.kind === "views" ? null : m))}
              />
            )}
            {menu?.kind === "save" && (
              <SaveViewDialog canShare={Boolean(definition?.canShare)} error={saveError} onSave={(n, s, d) => void saveView(n, s, d)} onClose={() => setMenu(null)} />
            )}
          </div>
          <div className="list-anchor">
            <button type="button" className="button" aria-haspopup="dialog" aria-expanded={menu?.kind === "columns"} onClick={() => setMenu(menu?.kind === "columns" ? null : { kind: "columns" })}>
              {t("lists.columns.open")}
            </button>
            {menu?.kind === "columns" && definition && current && (
              <ColumnChooser
                definition={definition}
                columns={current.columns}
                onChange={(columns) => update((s) => ({ ...s, columns }))}
                onReset={() => update((s) => ({ ...s, columns: defaultColumns(definition) }))}
                onClose={() => setMenu(null)}
              />
            )}
          </div>
          {definition?.printable && current && <ListPrintMenu listKey={listKey} state={current} />}
          {allowed(extensions.listActions.filter((item) => item.listKey === listKey), props.can ?? (() => true)).map((item) => (
            <item.component key={item.key} listKey={listKey} reload={reload} />
          ))}
          {props.actions}
        </div>
      </div>

      {definition && viewChoices.length > 0 && <ViewTabs choices={viewChoices} current={current?.view ?? null} counts={viewCounts} onPick={pickView} />}

      {current && definition && (current.conditions.length > 0 || current.baseFilter || current.groupBy) && (
        <ul className="list-chips" aria-label={t("lists.filter.active")}>
          {current.baseFilter && (
            <li className="list-chip">
              <span>{t("lists.filter.view")}</span>
              <button type="button" className="list-chip-remove" aria-label={t("lists.filter.remove", { label: t("lists.filter.view") })} onClick={() => update((s) => ({ ...s, baseFilter: null }))}>
                ×
              </button>
            </li>
          )}
          {current.conditions.map((condition, index) => {
            const label = conditionLabel(definition, condition, formatters);
            return (
              <li key={`${condition.column}-${index}`} className="list-chip">
                <span>{label}</span>
                <button
                  type="button"
                  className="list-chip-remove"
                  aria-label={t("lists.filter.remove", { label })}
                  onClick={() => update((s) => ({ ...s, conditions: s.conditions.filter((_, i) => i !== index) }))}
                >
                  ×
                </button>
              </li>
            );
          })}
          {current.groupBy && (
            <li className="list-chip">
              <span>{t("lists.group.chip", { column: columnLabel(definition, current.groupBy, t) })}</span>
              <button type="button" className="list-chip-remove" aria-label={t("lists.group.clear")} onClick={() => update((s) => ({ ...s, groupBy: null }))}>
                ×
              </button>
            </li>
          )}
          {canMatchAny(current.conditions) && (
            <li>
              <button
                type="button"
                className="button link list-match"
                aria-pressed={current.match === "any"}
                title={t("lists.filter.matchHint")}
                onClick={() => update((s) => ({ ...s, match: s.match === "any" ? "all" : "any" }))}
              >
                {t(current.match === "any" ? "lists.filter.matchAny" : "lists.filter.matchAll")}
              </button>
            </li>
          )}
          {(current.conditions.length > 0 || current.baseFilter) && (
            <li>
              <button type="button" className="button link" onClick={() => update((s) => ({ ...s, conditions: [], baseFilter: null, match: "all" }))}>
                {t("lists.filter.clearAll")}
              </button>
            </li>
          )}
        </ul>
      )}

      {(selected.size > 0 || allMatching) && (
        <div className="list-selectionbar" role="region" aria-label={selectionLabel}>
          <span aria-live="polite">{selectionLabel}</span>
          {!allMatching && !grouped && selected.size >= rows.loadedRows().length && total > selected.size && (
            <button type="button" className="button link" aria-keyshortcuts="Control+A" onClick={() => setAllMatching(true)}>
              {t("lists.selection.allMatching", { count: total })}
            </button>
          )}
          <button type="button" className="button" onClick={() => void copySelected()}>
            {t("lists.bulk.copy")}
          </button>
          {allowedBulk.map((action) => {
            const unavailable = allMatching && !action.runAll;
            return (
              <button
                key={action.key}
                type="button"
                className="button"
                disabled={unavailable}
                title={unavailable ? t("lists.bulk.chosenOnly") : undefined}
                onClick={() => {
                  const all = Boolean(allMatching && action.runAll && query);
                  const count = all ? total : selected.size;
                  const go = () =>
                    void Promise.resolve(all && action.runAll && query ? action.runAll(new URLSearchParams(query), total) : action.run([...selected.values()])).then((done) => {
                      if (done === false) return;
                      clearSelection();
                      rows.reload();
                    });
                  if (!action.confirm) {
                    go();
                    return;
                  }
                  setConfirming({
                    title: t(action.labelKey),
                    message: t(all ? (action.confirm.allMessageKey ?? action.confirm.messageKey) : action.confirm.messageKey, { count }),
                    confirmLabel: t(action.labelKey),
                    danger: action.confirm.danger,
                    run: go,
                  });
                }}
              >
                {t(action.labelKey)}
              </button>
            );
          })}
          <button type="button" className="button link" onClick={clearSelection}>
            {t("lists.selection.clear")}
          </button>
        </div>
      )}

      {notice && (
        <div className="list-notice" role="status">
          {notice}
        </div>
      )}
      {confirming && (
        <ConfirmDialog
          title={confirming.title}
          message={confirming.message}
          confirmLabel={confirming.confirmLabel}
          danger={confirming.danger}
          onCancel={() => setConfirming(null)}
          onConfirm={() => {
            const run = confirming.run;
            setConfirming(null);
            run();
          }}
        />
      )}
      {rows.error && (
        <div className="alert" role="alert">
          {rows.error.message}
          <button type="button" className="button link" onClick={rows.reload}>
            {t("lists.retry")}
          </button>
        </div>
      )}

      <div
        ref={bodyRef}
        className={`list-body${recordOpen ? (props.renderRecord ? " has-record has-form" : " has-record") : ""}`}
        style={formOpen ? ({ "--record-share": `${formShare}%` } as CSSProperties) : undefined}
      >
        {/* On paper the list holds the rows on screen: the printout says which, of how many, and
            where a printable list prints every row (the report engine's Print or export). It heads
            the rows, after an open record, which prints first (lists.css). */}
        {!grouped && rows.total !== null && rows.total > range.end - range.start && range.end > range.start && (
          <p className="print-only list-print-scope">
            {t(definition?.printable ? "lists.print.partialReport" : "lists.print.partial", { from: i18n.formatNumber(range.start + 1), to: i18n.formatNumber(range.end), total: i18n.formatNumber(rows.total) })}
          </p>
        )}
        <div ref={gridRef} className="list-scroll" onScroll={(e) => setScrollTop(e.currentTarget.scrollTop)}>
        <table
          ref={tableRef}
          id={`${id}-grid`}
          className="list-grid"
          style={{ minWidth: rowMinWidth }}
          role="grid"
          tabIndex={0}
          aria-label={t("lists.grid", { list: listName, count: grouped ? groups.length : total })}
          aria-rowcount={(grouped ? groups.length : total) + 1}
          aria-colcount={shown.length + 1 + (waiting.length > 0 ? 1 : 0)}
          aria-multiselectable={!grouped}
          aria-activedescendant={(grouped ? groups.length : total) > 0 ? activeRowId : undefined}
          onKeyDown={onGridKey}
        >
          <thead role="rowgroup" className="list-head">
          {grouped && current?.groupBy ? (
            <tr role="row" aria-rowindex={1} className="list-header list-group-header">
              <th role="columnheader" className="list-cell">
                {columnLabel(definition!, current.groupBy, t)}
              </th>
              <th role="columnheader" className="list-cell">
                {t("lists.group.rows")}
              </th>
              {totalsColumns.map((c) => (
                <th key={c.key} role="columnheader" className="list-cell type-number">
                  {t("lists.group.total", { column: t(c.labelKey) })}
                </th>
              ))}
            </tr>
          ) : (
          <tr role="row" aria-rowindex={1} className="list-header" style={{ gridTemplateColumns: columnsTemplate, minWidth: rowMinWidth, "--list-print-columns": printColumns } as CSSProperties}>
            <th role="columnheader" className="list-cell list-select">
              {!grouped && (
                <input
                  type="checkbox"
                  tabIndex={-1}
                  aria-label={t("lists.selection.all")}
                  checked={selected.size > 0 && selected.size >= rows.loadedRows().length}
                  onChange={(e) => (e.target.checked ? setSelected(new Map(rows.loadedRows().map((r) => [r.id, r]))) : clearSelection())}
                />
              )}
            </th>
            {visible.map((c, position) => {
              const sortIndex = relevance ? -1 : (current?.sort.findIndex((k) => k.column === c.key) ?? -1);
              const sortKey = sortIndex >= 0 ? current!.sort[sortIndex] : undefined;
              const filtered = current?.conditions.some((x) => x.column === c.key);
              const label = t(c.labelKey);
              return (
                <th
                  key={c.key}
                  role="columnheader"
                  data-column={c.key}
                  className={`list-cell list-headcell type-${c.type}${filtered ? " is-filtered" : ""}${position >= shownCount ? " is-waiting" : ""}`}
                  aria-sort={sortIndex === 0 ? (sortKey!.descending ? "descending" : "ascending") : undefined}
                >
                  {c.sortable ? (
                    <button
                      type="button"
                      className="list-sort"
                      title={`${label}\n${t("lists.sort.hint")}`}
                      onClick={(e) => update((s) => ({ ...s, sort: toggleSort(byRelevance({ ...s, search: appliedSearch }) ? [] : s.sort, c.key, e.shiftKey), sortChosen: true }))}
                    >
                      <span className="list-sort-label">{label}</span>
                      {sortKey && (
                        <span className="list-sort-mark" aria-label={t(sortKey.descending ? "lists.sort.state.descending" : "lists.sort.state.ascending")}>
                          {sortKey.descending ? "▼" : "▲"}
                          {current && current.sort.length > 1 ? sortIndex + 1 : ""}
                        </span>
                      )}
                    </button>
                  ) : (
                    <span className="list-headlabel" title={label}>{label}</span>
                  )}
                  <ColumnResizer
                    label={t("lists.column.resize", { column: label })}
                    onSize={(px) => setResized((r) => ({ ...r, [c.key]: Math.max(minimumPixels, Math.min(maxPixels, px)) }))}
                    current={(el) => resized[c.key] ?? el.getBoundingClientRect().width}
                    reset={() => setResized((r) => { const { [c.key]: _gone, ...rest } = r; return rest; })}
                  />
                  {(c.sortable || c.filterable || c.groupable) && (
                    <span className={`list-anchor${position >= shown.length / 2 ? " end" : ""}`}>
                      <button
                        type="button"
                        className="list-colmenu"
                        aria-haspopup="menu"
                        aria-expanded={menu?.kind === "column" && menu.column === c.key}
                        aria-label={t("lists.columnMenu", { column: label })}
                        onClick={() => setMenu(menu?.kind === "column" && menu.column === c.key ? null : { kind: "column", column: c.key })}
                      >
                        {filtered ? "◆" : "▾"}
                      </button>
                      {menu?.kind === "column" && menu.column === c.key && (
                        <Popover label={t("lists.columnMenu", { column: label })} role="menu" onClose={() => setMenu(null)} className="list-colpopover">
                          {c.sortable && (
                            <>
                              <button type="button" role="menuitem" className="list-menuitem" onClick={() => { update((s) => ({ ...s, sort: [{ column: c.key, descending: false }], sortChosen: true })); setMenu(null); }}>
                                {t("lists.sort.ascending")}
                              </button>
                              <button type="button" role="menuitem" className="list-menuitem" onClick={() => { update((s) => ({ ...s, sort: [{ column: c.key, descending: true }], sortChosen: true })); setMenu(null); }}>
                                {t("lists.sort.descending")}
                              </button>
                            </>
                          )}
                          {c.filterable && (
                            <button type="button" role="menuitem" className="list-menuitem" onClick={() => setMenu({ kind: "filter", column: c.key })}>
                              {t("lists.filter.open")}
                            </button>
                          )}
                          {c.groupable && (
                            <button type="button" role="menuitem" className="list-menuitem" onClick={() => { update((s) => ({ ...s, groupBy: c.key })); setMenu(null); }}>
                              {t("lists.group.by")}
                            </button>
                          )}
                          <button type="button" role="menuitem" className="list-menuitem" onClick={(e) => { const w = (e.currentTarget.closest("th") as HTMLElement).getBoundingClientRect().width; setResized((r) => ({ ...r, [c.key]: Math.min(maxPixels, (r[c.key] ?? w) + 64) })); setMenu(null); }}>
                            {t("lists.column.wider")}
                          </button>
                          <button type="button" role="menuitem" className="list-menuitem" onClick={(e) => { const w = (e.currentTarget.closest("th") as HTMLElement).getBoundingClientRect().width; setResized((r) => ({ ...r, [c.key]: Math.max(minimumPixels, (r[c.key] ?? w) - 64) })); setMenu(null); }}>
                            {t("lists.column.narrower")}
                          </button>
                          {resized[c.key] !== undefined && (
                            <button type="button" role="menuitem" className="list-menuitem" onClick={() => { setResized((r) => { const { [c.key]: _gone, ...rest } = r; return rest; }); setMenu(null); }}>
                              {t("lists.column.resetWidth")}
                            </button>
                          )}
                          {visible.length > 1 && (
                            <button type="button" role="menuitem" className="list-menuitem" onClick={() => { update((s) => ({ ...s, columns: s.columns.filter((k) => k !== c.key) })); setMenu(null); }}>
                              {t("lists.column.hide")}
                            </button>
                          )}
                        </Popover>
                      )}
                      {menu?.kind === "filter" && menu.column === c.key && current && (
                        <FilterEditor
                          column={c}
                          options={c.type === "reference" ? references?.[c.key]?.options : undefined}
                          search={c.type === "reference" ? references?.[c.key]?.search : undefined}
                          labelOf={c.type === "reference" ? references?.[c.key]?.label : undefined}
                          suggest={c.type === "text" ? props.filterValues?.[c.key] : undefined}
                          known={c.type === "text" ? valuesKnown.current[c.key] : undefined}
                          current={current.conditions.filter((x) => x.column === c.key)}
                          onApply={(conditions) => update((s) => ({ ...s, conditions: [...s.conditions.filter((x) => x.column !== c.key), ...conditions] }))}
                          onClose={() => setMenu(null)}
                        />
                      )}
                    </span>
                  )}
                </th>
              );
            })}
            {waiting.length > 0 && (
              <th role="columnheader" className="list-cell list-more">
                {roomShare !== null ? (
                  <button type="button" className="list-more-button" aria-label={waitingLabel} title={`${waitingLabel}\n${t("lists.columns.waitingRoom")}`} onClick={() => chooseShare(roomShare)}>
                    <span dir="ltr">{`+${i18n.formatNumber(waiting.length)}`}</span>
                  </button>
                ) : (
                  <span className="list-more-label" aria-label={waitingLabel} title={waitingLabel}>
                    <span dir="ltr">{`+${i18n.formatNumber(waiting.length)}`}</span>
                  </span>
                )}
              </th>
            )}
          </tr>
          )}
          </thead>

          {grouped ? (
            <tbody role="rowgroup" className="list-groups">
              {groups.map((group, index) => {
                const groupColumn = column(current!.groupBy!);
                const label = group.key === null ? t("lists.group.empty") : groupColumn ? formatValue(groupColumn, group.key, formatters) : String(group.key);
                return (
                  <tr
                    key={`${String(group.key)}-${index}`}
                    id={`${id}-group-${index}`}
                    role="row"
                    aria-rowindex={index + 2}
                    className={`list-group${index === active ? " is-active" : ""}`}
                    onMouseDown={() => setActive(index)}
                    onDoubleClick={() => drill(group)}
                  >
                    <td role="gridcell" className="list-cell list-group-key">
                      <button type="button" tabIndex={-1} className="button link" title={t("lists.group.open")} onClick={() => drill(group)}>
                        {label}
                      </button>
                    </td>
                    <td role="gridcell" className="list-cell list-group-count">
                      {t("lists.group.count", { count: group.count })}
                    </td>
                    {totalsColumns.map((c) => (
                      <td key={c.key} role="gridcell" className="list-cell type-number">
                        {groupTotal(c, group, formatters)}
                      </td>
                    ))}
                  </tr>
                );
              })}
            </tbody>
          ) : (
            <tbody role="rowgroup" className="list-rows" style={{ height: total * rowHeight }}>
              {rowsToRender}
            </tbody>
          )}
        </table>
          {!rows.loading && rows.total === 0 && (
            <div className="list-empty" role="status">
              {t("lists.empty")}
            </div>
          )}
        </div>

        {props.renderRecord && openId && (
          <RecordSplitter
            share={formShare}
            controls={`${id}-record`}
            body={bodyRef}
            onChange={chooseShare}
          />
        )}
        {props.renderRecord && openId && (
          <aside
            ref={formRef}
            id={`${id}-record`}
            className="list-record"
            role="region"
            aria-label={t("lists.record.title")}
            onKeyDown={(e) => {
              if (e.key === "Escape" && !e.defaultPrevented) {
                e.preventDefault();
                closeRecord();
              }
            }}
          >
            <FilterByFieldContext.Provider value={filterByField}>{props.renderRecord(openId, () => closeRecord(true), recordNavigation())}</FilterByFieldContext.Provider>
          </aside>
        )}
        {!props.renderRecord && openRow && definition && (
          <RecordPanel definition={definition} row={openRow} formatters={formatters} renderCell={props.renderCell} onClose={() => closeRecord(true)} />
        )}
      </div>
      <div className="list-statusbar muted">
        <span>{t("lists.keys")}</span>
      </div>
    </section>
    </FilterByWordContext.Provider>
  );
}

/** The divider between the list and a screen's record form: drag it, or focus it (Tab) and use
 * the arrow keys, Home and End; Enter or a double click switches between the standard and the
 * widest form. A window splitter in the ARIA sense, its value the form's share of the list body. */
function RecordSplitter({ share, controls, body, onChange }: { share: number; controls: string; body: { current: HTMLDivElement | null }; onChange: (share: number) => void }) {
  const { t, dir, formatNumber } = useI18n();
  const rtl = dir === "rtl";
  const [dragging, setDragging] = useState(false);
  // Alt+W from anywhere on the screen while the form is open (the splitter exists only then).
  useShortcut({
    id: "lists.widenRecord",
    chord: widenChord,
    labelKey: "lists.shortcut.widen",
    groupKey: "lists.shortcut.group",
    run: () => onChange(toggledShare(share)),
  });
  const fromPointer = (clientX: number) => {
    const rect = body.current?.getBoundingClientRect();
    return rect ? shareFromPointer(clientX, rect, rtl) : share;
  };
  return (
    <div
      role="separator"
      aria-orientation="vertical"
      aria-controls={controls}
      aria-label={t("lists.record.resize")}
      aria-valuemin={recordShare.min}
      aria-valuemax={recordShare.wide}
      aria-valuenow={share}
      aria-valuetext={t("lists.record.width", { percent: formatNumber(share) })}
      title={`${t("lists.record.resize")}\n${t("lists.record.resizeHint")}`}
      tabIndex={0}
      className={`list-splitter${dragging ? " is-dragging" : ""}`}
      onKeyDown={(event) => {
        if (event.altKey || event.ctrlKey || event.metaKey) return;
        const next = shareAfterKey(event.key, share, rtl);
        if (next === null) return;
        event.preventDefault();
        onChange(next);
      }}
      onDoubleClick={() => onChange(toggledShare(share))}
      onPointerDown={(event) => {
        if (event.button !== 0) return;
        event.preventDefault();
        event.currentTarget.setPointerCapture?.(event.pointerId);
        event.currentTarget.focus();
        setDragging(true);
      }}
      onPointerMove={(event) => {
        if (dragging) onChange(fromPointer(event.clientX));
      }}
      onPointerUp={(event) => {
        if (!dragging) return;
        event.currentTarget.releasePointerCapture?.(event.pointerId);
        setDragging(false);
        onChange(fromPointer(event.clientX));
      }}
      onPointerCancel={() => setDragging(false)}
    />
  );
}

function RecordPanel({
  definition,
  row,
  formatters,
  renderCell,
  onClose,
}: {
  definition: ListDefinition;
  row: Row;
  formatters: Formatters;
  renderCell?: Partial<Record<string, (row: Row) => ReactNode>>;
  onClose: () => void;
}) {
  const { t } = formatters;
  const heading = useRef<HTMLHeadingElement>(null);
  const titleColumn = definition.searchFields[0] ?? definition.columns[0]?.key;
  useEffect(() => {
    heading.current?.focus();
  }, [row.id]);
  return (
    <aside
      className="list-record"
      role="region"
      aria-label={t("lists.record.title")}
      onKeyDown={(e) => {
        if (e.key === "Escape") {
          e.preventDefault();
          onClose();
        }
      }}
    >
      <div className="list-record-head">
        <h2 ref={heading} tabIndex={-1}>
          {titleColumn ? String(row[titleColumn] ?? "") : t("lists.record.title")}
        </h2>
        <button type="button" className="button" onClick={onClose}>
          {t("lists.record.close")}
        </button>
      </div>
      <dl className="facts">
        {definition.columns.map((c) => (
          <div key={c.key} className="list-fact">
            <dt>{t(c.labelKey)}</dt>
            <dd>{renderCell?.[c.key]?.(row) ?? formatValue(c, row[c.key], formatters)}</dd>
          </div>
        ))}
      </dl>
    </aside>
  );
}

/** A text value as a box of its own direction (see .list-text): cut at its own end when it does not fit. */
function textBox(column: ListColumn, content: ReactNode): ReactNode {
  // dir="auto": the box's direction (and so the end its ellipsis cuts) is the value's own, not the
  // page's: a Latin name in an Arabic list is cut at its end, "Al Noor Technical Serv…", never at
  // its beginning (unicode-bidi alone orders the letters but leaves the ellipsis on the page's end).
  return column.type === "text" && typeof content === "string" ? (
    <span className="list-text" dir="auto">
      {content}
    </span>
  ) : (
    content
  );
}

/** A column's width in the grid template: a minimum in rem and a share of the rest. A column may
 * ask for less (a short code) or more (a legal name read in full) than its type gives it. */
function columnWidth(column: ListColumn): { min: number; share: number } {
  if (column.width === "narrow") {
    return { min: 6, share: 0.6 };
  }
  if (column.width === "wide") {
    return { min: 14, share: 2.2 };
  }
  switch (column.type) {
    case "boolean":
      return { min: 5.5, share: 0.6 };
    case "choice":
    case "number":
    case "money":
      return { min: 6.5, share: 0.7 };
    case "date":
    case "dateTime":
      return { min: 9, share: 0.9 };
    default:
      return { min: 10, share: 1.4 };
  }
}

/** Room for the header: a little over half a rem a character plus the column menu and padding,
 * up to 16rem (a longer label is cut with an ellipsis and keeps its full text as the button's title). */
function headerMinimum(label: string): number {
  return Math.min(16, Math.round(([...label].length * 0.56 + 3.25) * 100) / 100);
}

function minimumWidth(column: ListColumn, label: string): number {
  return Math.max(columnWidth(column).min, headerMinimum(label));
}

/** "/" in the search box goes to the search box (it is there already) when it would otherwise start
 * the search with a "/": the box is empty, or its whole text is selected and would be replaced. */
export function searchKeyIsGoTo(box: { value: string; selectionStart: number | null; selectionEnd: number | null }): boolean {
  if (box.value === "") return true;
  return box.selectionStart === 0 && box.selectionEnd === box.value.length;
}

/** The share each list's record forms needed on this page so far (see the form-fit effect): widths
 * only, emptied with everything else of the person when the identity ends (kernel/deviceState). */
const contentShares = identityScoped<string, number>();

/** Width of the selection column (the row's check box), in rem. */
const selectColumnRem = 2.25;

/** Pixels in a rem (the document's font size; 16 where nothing is laid out). */
function rootFontPixels(): number {
  const size = typeof document === "undefined" ? NaN : Number(getComputedStyle(document.documentElement).fontSize.replace(/px$/, ""));
  return size > 0 ? size : 16;
}

/** Whether the page is being laid out for paper. A print lays the screen out again at the paper's
 * width; the list keeps the widths it measured on screen, so a printout is the screen as it stands
 * and the same whatever has the focus (print-paper.spec.ts). */
function printing(): boolean {
  return typeof window !== "undefined" && typeof window.matchMedia === "function" && window.matchMedia("print").matches;
}

/** The key a header's measured need is kept under: its column and its label (each language's own). */
function headNeedKey(column: string, label: string): string {
  return `${column}\u0000${label}`;
}

/** The key the measured need of a column's values is kept under: its column and the language. */
/**
 * The room a cut cell asks for: its width and what its text lacks, up to 40rem of TEXT. The cap is on
 * the text, not the cell: a cell's padding and border come on top, so a value up to 40rem wide is
 * shown whole (critic-reported order effect in design.spec: an audit line of the 'fields' column a
 * few pixels under 40rem stayed cut by the cell's own padding, after other specs wrote long rows).
 */
export function valueRoom(td: HTMLElement, short: number, rem: number): number {
  const style = getComputedStyle(td);
  const box = td.getBoundingClientRect().width;
  const pixels = (value: string) => Number(value.replace(/px$/, "")) || 0;
  const padding = pixels(style.paddingInlineStart) + pixels(style.paddingInlineEnd);
  const border = Math.max(0, box - td.clientWidth);
  return Math.ceil(Math.min(40 * rem + padding + border, box + short) + 1);
}

function valueNeedKey(column: string, language: string): string {
  return `${column}\u0001${language}`;
}

/** The key the measured need of a column's values in view is kept under (whole values of 40rem or less). */
function viewNeedKey(column: string, language: string): string {
  return `${column}\u0002${language}`;
}

/** The key the measured need of a column's values in every row drawn is kept under (whole values of 40rem or less). */
function drawnNeedKey(column: string, language: string): string {
  return `${column}\u0003${language}`;
}

/** Whether a kept need is a values' need (measured on rows), not a header's. */
function isValueNeedKey(key: string): boolean {
  return key.includes("\u0001") || key.includes("\u0002") || key.includes("\u0003");
}

/** Rows past the frame's lower edge whose values are kept whole as those in view are: the rows one
 * turn of the mouse wheel brings in, so the columns do not change on the first scroll. */
const nearRows = 3;

/** Values with a fixed shape, which a column always shows whole (free text is cut at its end). */
function freeText(type: ListColumn["type"]): boolean {
  return !fixedShape(type);
}

function fixedShape(type: ListColumn["type"]): boolean {
  // A flag's label ("Whole company", "Archived") is as short and as known as a date: never cut
  // (critic p18 round 6: Document numbering cut "Whole company" in 31 of 44 rows at every width).
  return type === "date" || type === "dateTime" || type === "number" || type === "money" || type === "boolean";
}

/** What a view stores; the "modified" mark compares against it. */
function fingerprint(state: ListState): string {
  return JSON.stringify([state.search.trim(), sortText(state.sort), queryOf({ ...state, search: "" }).get("filter"), state.groupBy, state.columns]);
}

function viewBody(state: ListState, name: string, isDefault: boolean) {
  return {
    name,
    columns: state.columns,
    sort: sortText(state.sort),
    filter: queryOf({ ...state, search: "" }).get("filter"),
    search: state.search.trim() || null,
    groupBy: state.groupBy,
    isDefault,
  };
}

/** The address that prints or exports the list as it stands: its search, filter, sort, visible
 * columns and grouping, in the format and language asked for. */
export function listReportUrl(listKey: string, state: ListState, format: "pdf" | "csv" | "xlsx" | "json", language: string, numerals: string): string {
  const query = queryOf(state);
  query.set("columns", state.columns.join(","));
  if (state.groupBy) query.set("groupBy", state.groupBy);
  query.set("format", format);
  query.set("language", language);
  query.set("numerals", numerals);
  return `/api/reports/lists/${listKey}?${query}`;
}

/** Opens the list's Print or export menu (Alt+R prints the open record; with Shift, the list). */
export const listPrintChord = "Alt+Shift+KeyR";

/** Print the list as a report with what is on screen: PDF, CSV or Excel, each in English or
 * Arabic (column titles, choices and dates in the document's language), the screen's language
 * first. Alt+Shift+R opens the menu. */
function ListPrintMenu({ listKey, state }: { listKey: string; state: ListState }) {
  const { t, numerals, language } = useI18n();
  const [open, setOpen] = useState(false);
  const [failure, setFailure] = useState<string | null>(null);
  const menuRef = useRef<HTMLDivElement>(null);
  const buttonRef = useRef<HTMLButtonElement>(null);
  // When the menu opens, the server is asked for the same selection as one screenful (a request
  // that builds it exactly as the file will, columns and filter included): a selection it cannot build
  // shows a message here, in the screen's language, instead of a download the browser cancels silently.
  useEffect(() => setFailure(null), [state]);
  useEffect(() => {
    if (!open) return;
    setFailure(null);
    const abort = new AbortController();
    api("GET", listReportUrl(listKey, state, "json", language, language === "ar" ? numerals : "latn"), undefined, { signal: abort.signal }).catch((error: unknown) => {
      if (abort.signal.aborted) return;
      setFailure(t(error instanceof ApiError && error.status >= 400 && error.status < 500 ? "lists.print.refused" : "lists.print.failed"));
    });
    return () => abort.abort();
    // The selection cannot change while the menu is open; it is asked again each time it opens.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open]);
  useShortcut({
    id: "lists.print",
    chord: listPrintChord,
    labelKey: "lists.shortcut.print",
    keywordsKey: "lists.command.printKeywords",
    groupKey: "lists.shortcut.group",
    run: () => {
      setOpen(true);
      buttonRef.current?.focus();
    },
  });
  useEffect(() => {
    if (open) menuRef.current?.querySelector<HTMLElement>("[role=menuitem]")?.focus();
  }, [open]);
  const onKey = (event: KeyboardEvent<HTMLDivElement>) => {
    const items = [...(menuRef.current?.querySelectorAll<HTMLElement>("[role=menuitem]") ?? [])];
    const index = items.indexOf(document.activeElement as HTMLElement);
    if (event.key === "ArrowDown") items[(index + 1) % items.length]?.focus();
    else if (event.key === "ArrowUp") items[(index - 1 + items.length) % items.length]?.focus();
    else if (event.key === "Escape") setOpen(false);
    else return;
    event.preventDefault();
    event.stopPropagation();
  };
  const all: { key: string; format: "pdf" | "csv" | "xlsx"; language: string }[] = [
    { key: "lists.print.pdfEnglish", format: "pdf", language: "en" },
    { key: "lists.print.pdfArabic", format: "pdf", language: "ar" },
    { key: "lists.print.csvEnglish", format: "csv", language: "en" },
    { key: "lists.print.csvArabic", format: "csv", language: "ar" },
    { key: "lists.print.xlsxEnglish", format: "xlsx", language: "en" },
    { key: "lists.print.xlsxArabic", format: "xlsx", language: "ar" },
  ];
  // Each format in the screen's language first.
  const order = language === "ar" ? ["ar", "en"] : ["en", "ar"];
  const items = (["pdf", "csv", "xlsx"] as const).flatMap((format) => order.map((lang) => all.find((i) => i.format === format && i.language === lang)!));
  return (
    <div className="list-anchor menu-anchor" onBlur={(e) => !e.currentTarget.contains(e.relatedTarget as Node | null) && setOpen(false)}>
      <button
        ref={buttonRef}
        type="button"
        className="button"
        aria-haspopup="menu"
        aria-expanded={open}
        aria-keyshortcuts={chordForAria(listPrintChord)}
        title={chordKeys(listPrintChord).join("+")}
        onClick={() => setOpen(!open)}
      >
        {t("lists.print.open")}
      </button>
      {failure && (
        <div className="alert" role="alert">
          {failure}
        </div>
      )}
      {open && (
        <div className="menu" role="menu" ref={menuRef} aria-label={t("lists.print.open")} onKeyDown={onKey}>
          {items.map((item) => (
            <a
              key={item.key}
              role="menuitem"
              className="menu-item"
              href={listReportUrl(listKey, state, item.format, item.language, item.language === "ar" ? numerals : "latn")}
              download
              aria-disabled={failure ? true : undefined}
              onClick={(event) => (failure ? event.preventDefault() : setOpen(false))}
            >
              {t(item.key)}
            </a>
          ))}
        </div>
      )}
    </div>
  );
}

const minimumPixels = 56;
const maxPixels = 640;

/**
 * The edge of a column header: drag it with the pointer (double-click gives the column its natural
 * width back). From the keyboard the column's menu has Wider, Narrower and Reset width.
 * It sits at the column's end side, so it mirrors by itself in right-to-left.
 */
function ColumnResizer({ label, onSize, current, reset }: { label: string; onSize: (px: number) => void; current: (header: HTMLElement) => number; reset: () => void }) {
  const ref = useRef<HTMLSpanElement>(null);
  const header = () => ref.current?.closest("th") as HTMLElement;
  return (
    <span
      ref={ref}
      aria-hidden="true"
      title={label}
      className="list-resizer"
      onDoubleClick={reset}
      onPointerDown={(e) => {
        e.preventDefault();
        e.stopPropagation();
        const rtl = getComputedStyle(header()).direction === "rtl";
        const startX = e.clientX;
        const start = current(header());
        const move = (m: PointerEvent) => onSize(start + (rtl ? startX - m.clientX : m.clientX - startX));
        const up = () => {
          window.removeEventListener("pointermove", move);
          window.removeEventListener("pointerup", up);
        };
        window.addEventListener("pointermove", move);
        window.addEventListener("pointerup", up);
      }}
    />
  );
}
