import type { ModuleAction, PaletteItem, RecordAction, RecordPanelItem } from "../../kernel/extensions";
import { translate, type Language } from "../../kernel/i18n";
import { matchRoute, routes as allRoutes, type RouteDef } from "../../kernel/router";
import type { CommandDef } from "../../kernel/shortcuts";
import type { PaletteEntry } from "./CommandPalette";

type Translate = (key: string) => string;

const other = (language: Language): Language => (language === "ar" ? "en" : "ar");

/** The words of a keywords string ("invite, add, create" / "دعوة، إضافة"). */
export const keywordsOf = (text: string): string[] => text.split(/[,،;؛]/).map((w) => w.trim()).filter(Boolean);

/** What a text key says in both languages, for matching: the label in the other language and the
 * extra words in both. */
function matchTexts(language: Language, labelKey: string, keywordsKey: string | undefined): string[] {
  const texts = [translate(other(language), labelKey)];
  if (keywordsKey) for (const lang of [language, other(language)]) texts.push(...keywordsOf(translate(lang, keywordsKey)));
  return texts;
}

/**
 * The commands the screen on show offers right now, as palette entries ("On this screen"). The
 * shell's own (ids "shell.") are the palette's Actions already. A command runs once the palette
 * has closed and given the focus back, so a command that moves the focus (to a form's first field,
 * a menu's first item) keeps it.
 */
export function commandEntries(commands: CommandDef[], t: Translate, language: Language): PaletteEntry[] {
  const seen = new Set<string>();
  const entries: PaletteEntry[] = [];
  for (const command of commands) {
    if (command.id.startsWith("shell.")) continue;
    // Two keys for one action (Ctrl+S and Ctrl+Enter both save) are one entry.
    const title = command.label ?? t(command.labelKey);
    if (seen.has(title)) continue;
    seen.add(title);
    entries.push({
      id: `here:${command.id}`,
      title,
      keywords: command.label ? [] : matchTexts(language, command.labelKey, command.keywordsKey),
      icon: "bolt",
      chord: command.chord,
      run: () => void window.setTimeout(command.run, 0),
    });
  }
  return entries;
}

/**
 * The module actions a user may start: those whose permission the user's roles grant and whose
 * screen the user may open (the same permission the navigation checks). Every other action is
 * not offered at all.
 */
export function offeredActions(actions: ModuleAction[], can: (permission: string) => boolean, routes: RouteDef[] = allRoutes): ModuleAction[] {
  return actions.filter((action) => {
    if (!action.permission || !can(action.permission)) return false;
    if (action.requires?.some((permission) => !can(permission))) return false;
    const route = matchRoute(action.path, routes);
    return Boolean(route) && (!route!.permission || can(route!.permission));
  });
}

/** Module actions as palette entries; `start` opens the action's screen and runs its command. */
export function actionEntries(actions: ModuleAction[], t: Translate, language: Language, start: (action: ModuleAction) => void): PaletteEntry[] {
  return actions.map((action) => ({
    id: `module:${action.key}`,
    title: t(action.labelKey),
    keywords: matchTexts(language, action.labelKey, action.keywordsKey),
    icon: "bolt",
    command: action.command ? { id: action.command, screen: action.path } : undefined,
    available: action.available,
    run: () => start(action),
  }));
}

/** A record action chosen in the palette, as the shell runs it: open the record, then run its form's
 * command for that record (`command`), or do it at once (`run`). */
export type RecordActionStart = {
  key: string;
  /** Its name as offered (says what could not be done, if the record's form does not offer it). */
  title: string;
  /** The record's address. */
  path: string;
  /** The record's id: only that record's command runs. */
  record: string;
  command: string;
  then?: string;
};

/**
 * What can be done with a record found in the palette (Tab on it), besides opening it and copying its
 * name: the record actions its module registers, then the panels every record form offers that kind
 * of record (its history, its files), only those the user's roles allow (`permission`, every one of
 * `requires`, the panel's own permission and kind) and only for a record the action accepts (`when`).
 * An action that runs a command of the record's form needs the record's address to open.
 */
export function recordActionEntries(
  type: string,
  record: PaletteItem,
  can: (permission: string) => boolean,
  t: (key: string, params?: Record<string, string | number>) => string,
  language: Language,
  start: (action: RecordActionStart) => void,
  panels: RecordPanelItem[],
  actions: RecordAction[],
  userId: string | null = null,
): PaletteEntry[] {
  const entries: PaletteEntry[] = [];
  const name = { name: record.title };
  for (const action of offeredRecordActions(actions, type, record, can, userId)) {
    const title = t(action.labelKey, name);
    entries.push({
      id: `action:${action.key}`,
      title,
      keywords: [translate(other(language), action.labelKey, name), ...(action.keywordsKey ? [language, other(language)].flatMap((lang) => keywordsOf(translate(lang, action.keywordsKey!))) : [])],
      icon: "bolt",
      run: action.run
        ? () => void action.run!(record, { language })
        : () => start({ key: action.key, title, path: record.path!, record: record.id, command: action.command!, then: action.then }),
    });
  }
  if (record.path) {
    for (const panel of panels) {
      if (!panel.paletteLabelKey) continue;
      if (panel.permission && !can(panel.permission)) continue;
      if (panel.appliesTo && !panel.appliesTo(type, can)) continue;
      const title = t(panel.paletteLabelKey, name);
      entries.push({
        id: `panel:${panel.key}`,
        title,
        keywords: [translate(other(language), panel.paletteLabelKey, name)],
        icon: panel.key.includes("attach") ? "attach" : "history",
        run: () => start({ key: panel.key, title, path: record.path!, record: record.id, command: panel.paletteCommand ?? `forms.panel.${panel.key}.show` }),
      });
    }
  }
  return entries;
}

/** The record actions offered for one record: of its kind, granted by the user's roles, accepted by
 * the record, and (for one that runs a command of the record's form) with an address to open. */
export function offeredRecordActions(actions: RecordAction[], type: string, record: PaletteItem, can: (permission: string) => boolean, userId: string | null = null): RecordAction[] {
  return actions.filter(
    (action) =>
      action.type === type &&
      Boolean(action.permission) &&
      can(action.permission) &&
      !(action.requires ?? []).some((permission) => !can(permission)) &&
      (!action.command || Boolean(record.path)) &&
      (!action.when || action.when(record, { can, userId })),
  );
}
