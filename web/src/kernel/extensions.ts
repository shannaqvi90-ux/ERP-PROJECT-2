import type { ComponentType } from "react";
import type { Language } from "./format";

/**
 * Extension points of the app shell. A module contributes to the shell from its own folder by
 * exporting `extensions` from `src/modules/<module>/extensions.ts(x)`; nothing central is edited.
 *
 *  - `topbar`: controls in the top bar's context area, right after the workspace name (inline
 *    start side). This is where the active company/branch switcher goes (p02). Each item renders
 *    with no props, reads what it needs through useSession()/useI18n(), and may register its own
 *    shortcut with useShortcut() (it then appears in the shortcut help sheet).
 *  - `status`: short facts in the status line (inline end side).
 *  - `home`: cards of the home screen that say what needs doing (counts of what waits for the user,
 *    each leading to its screen); see kernel/home.tsx.
 *  - `palette`: sources of command palette entries: records found by what the user types
 *    (`minLength` >= 1) or a fixed set of actions (`minLength` 0, for example "switch to company X").
 *  - `actions`: what the module lets a user start from anywhere by typing in the command palette
 *    (New user, New company, Print or export the branches list ...). An action opens its screen and,
 *    with `command`, then runs that screen's own command (registered with useCommand/useShortcut),
 *    so the palette starts exactly what the screen's button or key would. The palette offers an
 *    action only to a user whose roles grant its `permission` and the permission of the screen it
 *    opens; the screen's command is the second check (a screen that does not offer the action at
 *    the moment registers no command, and the palette says so instead of doing anything).
 *    Commands of the screen on show are listed by the palette as well, first ("On this screen").
 *
 * Every item may name a `permission`; the shell shows it only to users whose roles grant it.
 * The API enforces permissions anyway; hiding is so screens never offer what the user cannot do.
 */
export type SlotItem = {
  key: string;
  /** Lower comes first. */
  order?: number;
  permission?: string;
  component: ComponentType;
};

export type PaletteItem = {
  id: string;
  /** Already translated or data text (a record's name). */
  title: string;
  subtitle?: string;
  /** Opens this address; or `run` for an action. */
  path?: string;
  run?: () => void | Promise<void>;
  /** Text written left to right whatever the screen direction (e-mails, codes). */
  ltr?: boolean;
  /** More things to do with this record (Tab in the palette lists them after "Open" and "Copy"). */
  actions?: PaletteItemAction[];
  /**
   * Fields of the record that its module's record actions read (`recordActions`: its e-mail to write
   * to, its phone to call, its tax number to copy, whether it was ever signed in to). Data, never shown
   * as it is.
   */
  data?: Readonly<Record<string, unknown>>;
};

/** One thing to do with a record found in the palette: open an address or run something. */
export type PaletteItemAction = { id: string; title: string; path?: string; run?: () => void | Promise<void> };

export type PaletteSourceContext = { language: Language; signal: AbortSignal };

/** A source's answer: the records to show and, when the source knows it, how many match in all. */
export type PaletteResult = { items: PaletteItem[]; total?: number };

export type PaletteSource = {
  key: string;
  /** String key of the heading the results appear under. */
  labelKey: string;
  permission?: string;
  /** Characters typed before the source is asked; 0 means it also answers an empty query. */
  minLength: number;
  search: (query: string, context: PaletteSourceContext) => Promise<PaletteItem[] | PaletteResult>;
  /**
   * The address of a screen that lists every match of the query. When the source matched more
   * than it shows (or does not say how many matched), the palette ends its results with a "Show
   * all matches" entry that opens it.
   */
  showAll?: (query: string) => string;
  /**
   * The kind of record its results are (the audited record type, `schema.table`), when each opens
   * that record's form (`path`). Tab on one of them then lists what can be done with that record:
   * the record actions its module registers for the kind (`recordActions`) and the panels every
   * record form offers it (its history, its files), only those the user's roles allow.
   */
  type?: string;
};

/**
 * One thing to do with a record found in the command palette (Tab on the record lists them), the
 * same thing its form offers: with `command`, the palette opens the record and runs that command of
 * the record's own form once the form offers it for that very record (a command registered with
 * `record`, the id of the record it acts on), so the form's own checks decide, as for its button;
 * with `run`, it is done at once with the record found (write it an e-mail, copy its tax number).
 * Offered only to a user whose roles grant `permission` and every one of `requires`, and only for a
 * record `when` accepts (a user who has signed in cannot be deleted).
 */
/** What a record action's `when` may ask besides the record: the signed-in user's permissions and id. */
export type RecordActionContext = { can: (permission: string) => boolean; userId: string | null };

export type RecordAction = {
  key: string;
  /** The kind of record it acts on: a palette source's `type`. */
  type: string;
  /** String key of its name; may name the record as {name}. */
  labelKey: string;
  /** String key of extra words people type for it, in each language. */
  keywordsKey?: string;
  permission: string;
  requires?: string[];
  when?: (record: PaletteItem, context: RecordActionContext) => boolean;
  /** The id of the record form's command to run (registered with `record`). */
  command?: string;
  /** A second command of the same record to run once the form offers it after the first ran. */
  then?: string;
  run?: (record: PaletteItem, context: { language: Language }) => void | Promise<void>;
};

/** An action a module offers in the command palette from anywhere (see `actions` above). */
export type ModuleAction = {
  key: string;
  /** String key of the action's name; matched in both languages. */
  labelKey: string;
  /** String key of extra words people type for it ("invite, add, create"), in each language. */
  keywordsKey?: string;
  /** What the user's roles must grant (besides the screen's own permission). */
  permission: string;
  /** The screen the action happens on (a route path). */
  path: string;
  /** Id of the screen command to run once the screen offers it (useCommand/useShortcut). */
  command?: string;
  /** Further permissions the action needs besides `permission` (all of them). */
  requires?: string[];
  /**
   * For a command a record offers (Copy role, Show the sign-in history): string key of what the
   * user is asked to do on the screen first ("Choose the role to copy, then press Enter"). The
   * action then waits, as long as its screen is shown, for the record the user opens to offer the
   * command; leaving the screen drops it.
   */
  pick?: string;
  /** A second command to run once the screen offers it after the first ran (the history tab
   * opened, then Allow sign-in again). */
  then?: string;
  /**
   * For an action its screen offers only in some cases that permissions do not decide (New branch
   * needs a company the user may add a branch to): asked each time the palette opens, with the
   * screen's own test; the action is offered only once it answers true.
   */
  available?: () => Promise<boolean>;
};

/**
 * A "go to" key for one of the module's navigation entries: G, then this key, opens the entry's
 * screen from anywhere a field does not have the focus (the shell, goTo.tsx). Keys are positions
 * (KeyboardEvent.code), so they work the same with an Arabic keyboard layout. Offered only to a
 * user whose navigation lists the entry.
 */
export type GoToKey = {
  key: string;
  /** The navigation entry's key (the server's menu entry). */
  menu: string;
  /** A letter key, "KeyA" to "KeyZ"; "KeyH" is the shell's own (Home), "KeyG" the lead key. */
  code: string;
};

/** Whether a go-to key is one the shell keeps for itself (G leads, H is Home). */
export function isReservedGoToCode(code: string): boolean {
  return code === "KeyG" || code === "KeyH";
}

/** What a record panel is told about the record form it sits in. */
export type RecordPanelProps = {
  /** The kind of record (the server's audited record type, `schema.table`). */
  type: string;
  id: string;
  /** Changes every time the form saves the record (a panel that shows its history reads it again). */
  revision: number;
  open: boolean;
  setOpen: (open: boolean) => void;
};

/**
 * A panel every record form offers for the record it shows (p07: the record's history; later the
 * record's attachments, approvals ...). `summary` renders under the form's heading, a short line
 * that may open the panel; `panel` renders below the form while open. The form's toolbar carries a
 * button that opens and closes it, and `chord` does the same from the keyboard. A form names the
 * kind of record it shows (RecordForm's `record`); a new record has no panels.
 */
export type RecordPanelItem = {
  key: string;
  order?: number;
  permission?: string;
  /** String key of the toolbar button and of its shortcut's name. */
  labelKey: string;
  chord?: string;
  summary?: ComponentType<RecordPanelProps>;
  panel: ComponentType<RecordPanelProps>;
  /** Draws the panel below the form whether or not it was opened (a panel that is part of the record's screen, such as its
   * files); the toolbar button then does something of its own (`toolbar`) instead of opening and closing it. */
  always?: boolean;
  /** Replaces the toolbar's open/close button (it registers its own key and command). */
  toolbar?: ComponentType<RecordPanelProps>;
  /**
   * The panel as a thing to do with a record found in the command palette (Tab on the record):
   * string key of its name there ("Show the history"). Left out, the palette does not offer it.
   */
  paletteLabelKey?: string;
  /** The record's command that shows the panel (registered with `record`); by default the one the
   * form registers for it, `forms.panel.<key>.show`. */
  paletteCommand?: string;
  /** For panels only some kinds of record have (files): whether a record of `type` has it for this user. */
  appliesTo?: (type: string, can: (permission: string) => boolean) => boolean;
};

/**
 * Records of another kind that a kind of record's history also lists (p11: the uploads and deletes of a record's files in the
 * record's own history). `child` is the audited kind (`schema.table`) the audit trail serves by the parent's id (the kind's owner column),
 * `labelKey` names it on each of its entries, `hide` lists fields of it that are the link, not news.
 */
export type HistoryChild = { key: string; parent: string; child: string; labelKey: string; permission?: string; hide?: string[] };

/**
 * A control a module adds to the toolbar of another module's list (p14: the Import button of a list of records that can be imported).
 * `listKey` is the registered list; the component gets the list's key and a function that reads its rows again.
 */
export type ListActionItem = {
  key: string;
  listKey: string;
  order?: number;
  permission?: string;
  component: ComponentType<{ listKey: string; reload: () => void }>;
};

export type ModuleExtensions = {
  listActions?: ListActionItem[];
  history?: HistoryChild[];
  topbar?: SlotItem[];
  status?: SlotItem[];
  /** Cards of the home screen: what needs doing, from the module (kernel/home.tsx). */
  home?: SlotItem[];
  palette?: PaletteSource[];
  actions?: ModuleAction[];
  goTo?: GoToKey[];
  record?: RecordPanelItem[];
  /** What can be done with a record found in the command palette (Tab on it): see RecordAction. */
  recordActions?: RecordAction[];
};

type ExtensionModule = { extensions?: ModuleExtensions };

const found = import.meta.glob<ExtensionModule>("../modules/*/extensions.{ts,tsx}", { eager: true });

export function collectExtensions(sources: Record<string, ExtensionModule>): Required<ModuleExtensions> {
  const all: Required<ModuleExtensions> = { topbar: [], status: [], home: [], palette: [], actions: [], goTo: [], record: [], history: [], listActions: [], recordActions: [] };
  const goToCodes = new Map<string, string>();
  const seen = new Set<string>();
  for (const [path, module] of Object.entries(sources).sort(([a], [b]) => a.localeCompare(b))) {
    const name = /modules\/([^/]+)\//.exec(path)?.[1] ?? path;
    const ext = module.extensions;
    if (!ext) continue;
    for (const [slot, items] of Object.entries(ext) as [keyof ModuleExtensions, { key: string }[] | undefined][]) {
      for (const item of items ?? []) {
        if (!item.key.startsWith(`${name}.`)) throw new Error(`Extension "${item.key}" of module ${name} must start with "${name}."`);
        const id = `${slot}:${item.key}`;
        if (seen.has(id)) throw new Error(`Extension "${item.key}" is registered twice in ${slot}`);
        seen.add(id);
      }
    }
    all.topbar.push(...(ext.topbar ?? []));
    all.status.push(...(ext.status ?? []));
    all.home.push(...(ext.home ?? []));
    all.palette.push(...(ext.palette ?? []));
    all.record.push(...(ext.record ?? []));
    all.history.push(...(ext.history ?? []));
    all.listActions.push(...(ext.listActions ?? []));
    for (const action of ext.actions ?? []) {
      if (!action.permission) throw new Error(`Action "${action.key}" of module ${name} names no permission`);
      if ((action.pick || action.then) && !action.command) throw new Error(`Action "${action.key}" of module ${name} asks for a record or a second command but runs no command`);
      if (!action.path.startsWith(`/${name}/`)) throw new Error(`Action "${action.key}" of module ${name} must happen on one of its own screens (/${name}/...)`);
      all.actions.push(action);
    }
    for (const action of ext.recordActions ?? []) {
      if (!action.permission) throw new Error(`Record action "${action.key}" of module ${name} names no permission`);
      if (Boolean(action.command) === Boolean(action.run)) throw new Error(`Record action "${action.key}" of module ${name} must either run a command of the record's form or run something itself, not both or neither`);
      if (action.then && !action.command) throw new Error(`Record action "${action.key}" of module ${name} has a second command but no first`);
      all.recordActions.push(action);
    }
    for (const go of ext.goTo ?? []) {
      if (!/^Key[A-Z]$/.test(go.code)) throw new Error(`Go-to key "${go.key}" of module ${name} must be a letter key (KeyA to KeyZ), not "${go.code}"`);
      if (isReservedGoToCode(go.code)) throw new Error(`Go-to key "${go.key}" of module ${name} uses ${go.code}, which the shell keeps for itself`);
      const taken = goToCodes.get(go.code);
      if (taken) throw new Error(`Go-to key ${go.code} of "${go.key}" is already used by "${taken}"`);
      if (!go.menu.startsWith(`${name}.`)) throw new Error(`Go-to key "${go.key}" of module ${name} must open one of its own navigation entries (${name}....)`);
      goToCodes.set(go.code, go.key);
      all.goTo.push(go);
    }
  }
  const byOrder = (a: SlotItem, b: SlotItem) => (a.order ?? 100) - (b.order ?? 100) || a.key.localeCompare(b.key);
  all.topbar.sort(byOrder);
  all.status.sort(byOrder);
  all.home.sort(byOrder);
  all.listActions.sort((a, b) => (a.order ?? 100) - (b.order ?? 100) || a.key.localeCompare(b.key));
  all.record.sort((a, b) => (a.order ?? 100) - (b.order ?? 100) || a.key.localeCompare(b.key));
  // A record action acts on records some palette source finds; one for a kind no source finds could never be offered.
  const kinds = new Set(all.palette.map((source) => source.type).filter(Boolean));
  for (const action of all.recordActions) {
    if (!kinds.has(action.type)) throw new Error(`Record action "${action.key}" acts on "${action.type}", which no command palette source finds`);
  }
  return all;
}

export const extensions = collectExtensions(found);

/** The items a user may see. */
export function allowed<T extends { permission?: string }>(items: T[], can: (permission: string) => boolean): T[] {
  return items.filter((item) => !item.permission || can(item.permission));
}
