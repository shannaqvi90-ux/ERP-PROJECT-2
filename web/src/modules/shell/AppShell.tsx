import { useOverflowTitles } from "../../kernel/overflowTitles";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { flushSync } from "react-dom";
import { allowed, extensions, type ModuleAction } from "../../kernel/extensions";
import { Icon } from "../../kernel/icons";
import { translate, useDocumentTitle, useI18n, type Language } from "../../kernel/i18n";
import { PrintDocument } from "../../kernel/print";
import { Link, matchRoute, navigate, splitPath, useNavigationKey, usePath } from "../../kernel/router";
import { sessionUserName, useSession, type Session } from "../../kernel/session";
import { Keys, chordForAria, useEveryCommand, useShortcut } from "../../kernel/shortcuts";
import { Breadcrumbs } from "./Breadcrumbs";
import { CommandPalette, type PaletteEntry } from "./CommandPalette";
import { LanguageToggle, languageChord } from "./LanguageToggle";
import { BrandMark } from "./BrandMark";
import { LookControls } from "./LookControls";
import { chooseDensity, chooseTheme, storedDensity, type ThemeChoice } from "../../kernel/theme";
import { NavPane } from "./NavPane";
import { actionEntries, offeredActions, type RecordActionStart } from "./paletteActions";
import { GoToHint, goToTargets, useGoTo } from "./goTo";
import { entryFor, groupLabelKey } from "./navigation";
import { PreferencesDialog } from "./PreferencesDialog";
import { ShortcutHelp } from "./ShortcutHelp";
import { ToastHost } from "../../kernel/ui";
import { usePreferenceActions } from "./usePreferenceActions";

export const shellChords = {
  palette: "Mod+KeyK",
  help: "Shift+Slash",
  helpAnywhere: "Mod+Slash",
  navigation: "Alt+KeyM",
  home: "Alt+KeyH",
  preferences: "Alt+KeyP",
  toggleNavigation: "Alt+KeyB",
} as const;

const navKey = "erp.navOpen";
/** How long a module action waits for its screen to offer the command it runs. */
const commandWaitMs = 5000;
const recentKey = (userId: string) => `erp.recent.${userId}`;
const maxRecent = 5;

/** Phone-width windows: the navigation pane lies over the screen instead of beside it. */
const narrowQuery = "(max-width: 600px)";
const isNarrow = () => (typeof window.matchMedia === "function" ? window.matchMedia(narrowQuery).matches : false);

/** The pane's open or closed state beside the screen, as this device last left it on a wide
 * window (open unless it was closed). */
function readWideNavOpen(): boolean {
  try {
    const stored = localStorage.getItem(navKey);
    if (stored !== null) return stored !== "0";
  } catch {
    // Not remembered: the default below.
  }
  return true;
}

/** Open beside the screen on a desktop as last left there; closed over it on a phone until asked for. */
function readNavOpen(): boolean {
  return isNarrow() ? false : readWideNavOpen();
}

function readRecent(userId: string): string[] {
  try {
    const parsed = JSON.parse(localStorage.getItem(recentKey(userId)) ?? "[]") as unknown;
    return Array.isArray(parsed) ? parsed.filter((p): p is string => typeof p === "string").slice(0, maxRecent) : [];
  } catch {
    return [];
  }
}

const other = (language: Language): Language => (language === "ar" ? "en" : "ar");

/**
 * The signed-in frame, dense and keyboard first: top bar (navigation toggle, workspace and its
 * context switchers, command palette, language, help, user, sign out), the module navigation
 * pane, breadcrumbs, the screen, and a status line. Navigation, palette and breadcrumbs offer only
 * what the user's roles grant; a screen the user cannot open shows "No access" if reached by
 * address. Everything is reachable without a mouse (see the shortcut help sheet: ? or Ctrl+/).
 */
export function AppShell({ session }: { session: Session }) {
  useOverflowTitles();
  const { t, language, numerals, format } = useI18n();
  const { signOut, can } = useSession();
  const { changeLanguage, changeNumerals } = usePreferenceActions();
  const path = usePath();
  // Every navigation opens the screen again on its address, the same screen included (a second
  // record from the first one's, a screen's own list from one of its records).
  const navigationKey = useNavigationKey();
  // A screen of a module the workspace has off is gone: its address answers like any unknown page (p17).
  const matched = matchRoute(path);
  const route = matched?.module && session.modulesOff?.includes(matched.module) ? undefined : matched;
  const mainRef = useRef<HTMLElement>(null);
  const navRef = useRef<HTMLElement>(null);
  const [navOpen, setNavOpen] = useState(readNavOpen);
  const [dialog, setDialog] = useState<"palette" | "help" | "preferences" | null>(null);
  const [recent, setRecent] = useState(() => readRecent(session.user.id));
  const tenantName = language === "ar" ? session.tenant.nameAr : session.tenant.nameEn;
  const userName = sessionUserName(session.user, language);

  // The printed time is the moment of printing (Ctrl+P or the palette's Print), not of opening.
  const [printedAt, setPrintedAt] = useState(() => new Date());
  useEffect(() => {
    const stamp = () => flushSync(() => setPrintedAt(new Date()));
    window.addEventListener("beforeprint", stamp);
    return () => window.removeEventListener("beforeprint", stamp);
  }, []);
  const entry = entryFor(session.menu, path);

  const allowedRoute = route && (!route.permission || can(route.permission));
  const Screen = allowedRoute ? route.component : null;
  const titleKey = route ? route.titleKey : "shell.notFound.title";

  useDocumentTitle(titleKey);

  // A new screen takes the focus, unless it already put the focus somewhere inside itself.
  useEffect(() => {
    const main = mainRef.current;
    if (main && !main.contains(document.activeElement)) main.focus({ preventScroll: true });
    // On a phone the pane covers the screen: opening a screen puts it away.
    if (isNarrow()) setNavOpen(false);
  }, [path, navigationKey]);

  // Only the wide window's choice is remembered: on a phone the pane closes by itself whenever a
  // screen opens, which says nothing about the desktop. A window that turns wide again gets the
  // pane back as it was left there; one that turns narrow puts it away (critic p04 round 7).
  const [narrow, setNarrow] = useState(isNarrow);
  useEffect(() => {
    if (typeof window.matchMedia !== "function") return;
    const query = window.matchMedia(narrowQuery);
    const changed = () => {
      setNarrow(query.matches);
      setNavOpen(query.matches ? false : readWideNavOpen());
    };
    query.addEventListener?.("change", changed);
    return () => query.removeEventListener?.("change", changed);
  }, []);
  useEffect(() => {
    if (narrow) return;
    try {
      localStorage.setItem(navKey, navOpen ? "1" : "0");
    } catch {
      // Remembered for this visit only.
    }
  }, [navOpen, narrow]);

  const rememberScreen = useCallback(
    (target: string) => {
      setRecent((list) => {
        const next = [target, ...list.filter((p) => p !== target)].slice(0, maxRecent);
        try {
          localStorage.setItem(recentKey(session.user.id), JSON.stringify(next));
        } catch {
          // Not remembered on this device.
        }
        return next;
      });
    },
    [session.user.id],
  );

  const focusNavigation = useCallback(() => {
    setNavOpen(true);
    window.setTimeout(() => {
      const nav = navRef.current;
      (nav?.querySelector<HTMLElement>('a[tabindex="0"]') ?? nav?.querySelector<HTMLElement>("a"))?.focus();
    }, 0);
  }, []);

  const close = useCallback(() => setDialog(null), []);
  const group = "shell.shortcuts.group.general";
  const navGroup = "shell.shortcuts.group.navigation";
  useShortcut({ id: "shell.palette", chord: shellChords.palette, labelKey: "shell.action.palette", groupKey: group, inDialogs: true, run: () => setDialog((d) => (d === "palette" ? null : "palette")) });
  useShortcut({ id: "shell.help", chord: shellChords.help, labelKey: "shell.action.shortcuts", groupKey: group, run: () => setDialog("help") });
  useShortcut({ id: "shell.helpAnywhere", chord: shellChords.helpAnywhere, labelKey: "shell.action.shortcuts", groupKey: group, inDialogs: true, run: () => setDialog((d) => (d === "help" ? null : "help")) });
  useShortcut({ id: "shell.preferences", chord: shellChords.preferences, labelKey: "shell.action.preferences", groupKey: group, run: () => setDialog("preferences") });
  // G, then a letter: Home and every listed screen whose module gave it a key (goTo.tsx).
  const goTo = useMemo(() => goToTargets(session.menu, extensions.goTo), [session.menu]);
  const goToWaiting = useGoTo(goTo, (target) => navigate(target.path));

  // A user whose roles open no screen has no navigation pane (NavPane hides it): its commands
  // are not offered, in the palette, on the help sheet or by their keys (critic p04 round 8).
  const hasNavigation = session.menu.length > 0;
  useShortcut({ id: "shell.navigation", chord: shellChords.navigation, labelKey: "shell.action.focusNav", groupKey: navGroup, run: focusNavigation, enabled: hasNavigation });
  useShortcut({ id: "shell.home", chord: shellChords.home, labelKey: "shell.action.home", groupKey: navGroup, run: () => navigate("/") });
  useShortcut({
    id: "shell.toggleNavigation",
    chord: shellChords.toggleNavigation,
    labelKey: "shell.action.toggleNav",
    groupKey: navGroup,
    run: () => setNavOpen((o) => !o),
    enabled: hasNavigation,
  });

  const screens = useMemo<PaletteEntry[]>(() => {
    const home: PaletteEntry = {
      id: "screen:/",
      title: t("shell.home.title"),
      keywords: [translate(other(language), "shell.home.title")],
      icon: "home",
      path: "/",
      chord: shellChords.home,
    };
    return [
      home,
      ...session.menu.map<PaletteEntry>((item) => {
        const groupKey = item.group ? groupLabelKey(item.group) : null;
        return {
          id: `screen:${item.path}`,
          title: t(item.labelKey),
          subtitle: groupKey ? t(groupKey) : undefined,
          keywords: [translate(other(language), item.labelKey), ...(groupKey ? [translate(other(language), groupKey)] : []), item.path],
          icon: "screen",
          path: item.path,
        };
      }),
    ];
  }, [session.menu, t, language]);

  const actions = useMemo<PaletteEntry[]>(() => {
    const both = (key: string) => [translate(other(language), key)];
    const nextLanguage = other(language);
    const nextDigits = numerals === "arab" ? "latn" : "arab";
    return [
      { id: "action:language", title: t(`shell.action.language.${nextLanguage}`), keywords: [...both(`shell.action.language.${nextLanguage}`), "language", "اللغة", "عربي", "arabic", "english"], icon: "globe", chord: languageChord, run: () => changeLanguage(nextLanguage) },
      { id: "action:digits", title: t(`shell.action.digits.${nextDigits}`), keywords: [...both(`shell.action.digits.${nextDigits}`), "digits", "numbers", "أرقام"], icon: "keyboard", run: () => changeNumerals(nextDigits) },
      ...(["light", "dark", "hc", "system"] as ThemeChoice[]).map((choice) => ({
        id: `action:theme:${choice}`,
        title: t(`shell.action.theme.${choice}`),
        keywords: [...both(`shell.action.theme.${choice}`), "theme", "السمة", "appearance", "المظهر"],
        icon: (choice === "light" ? "sun" : choice === "dark" ? "moon" : choice === "hc" ? "contrast" : "screen") as "sun" | "moon" | "contrast" | "screen",
        run: () => chooseTheme(choice),
      })),
      {
        id: "action:density",
        title: t(`shell.action.density.${storedDensity() === "compact" ? "comfortable" : "compact"}`),
        keywords: [...both("shell.look.density"), "density", "الكثافة", "rows"],
        icon: "menu" as const,
        run: () => chooseDensity(storedDensity() === "compact" ? "comfortable" : "compact"),
      },
      { id: "action:preferences", title: t("shell.action.preferences"), keywords: both("shell.action.preferences"), icon: "user", chord: shellChords.preferences, run: () => setDialog("preferences") },
      { id: "action:shortcuts", title: t("shell.action.shortcuts"), keywords: both("shell.action.shortcuts"), icon: "help", chord: shellChords.helpAnywhere, run: () => setDialog("help") },
      ...(hasNavigation
        ? [
            { id: "action:navigation", title: t("shell.action.focusNav"), keywords: both("shell.action.focusNav"), icon: "menu" as const, chord: shellChords.navigation, run: focusNavigation },
            { id: "action:toggleNavigation", title: t("shell.action.toggleNav"), keywords: both("shell.action.toggleNav"), icon: "menu" as const, chord: shellChords.toggleNavigation, run: () => setNavOpen((o) => !o) },
          ]
        : []),
      { id: "action:print", title: t("shell.action.print"), keywords: both("shell.action.print"), icon: "print", run: () => void window.setTimeout(() => window.print(), 50) },
      { id: "action:signOut", title: t("shell.action.signOut"), keywords: both("shell.action.signOut"), icon: "signOut", run: () => void signOut() },
    ];
  }, [t, language, numerals, changeLanguage, changeNumerals, focusNavigation, signOut, hasNavigation]);

  // Actions the modules offer from anywhere (New user, New company, Print or export a list ...):
  // only those the user's roles grant, on a screen the user may open. Starting one opens its screen
  // and runs the screen's own command there, once the screen offers it.
  const [pending, setPending] = useState<{ action: ModuleAction; at: number; record?: string; title?: string } | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const startAction = useCallback((action: ModuleAction) => {
    setNotice(null);
    if (splitPath(window.location.pathname).screen !== action.path) navigate(action.path);
    if (action.command) setPending({ action, at: Date.now() });
  }, []);
  // A record found in the palette, and one of the things its form offers chosen with Tab (Reset
  // password, Copy role, Show the history): the record opens and that command of its form runs, for
  // that record only, once the form offers it (its own checks decide, as for its button).
  const startRecordAction = useCallback((start: RecordActionStart) => {
    setNotice(null);
    const pathname = start.path.split(/[?#]/)[0]!;
    if (window.location.pathname !== pathname) navigate(start.path);
    const screen = splitPath(pathname).screen;
    setPending({
      action: { key: start.key, labelKey: "", permission: "", path: screen, command: start.command, then: start.then },
      record: start.record,
      title: start.title,
      at: Date.now(),
    });
  }, []);
  // A note that an action could not run belongs to the screen it was said on.
  useEffect(() => setNotice(null), [path]);
  const moduleActions = useMemo(
    () => actionEntries(offeredActions(extensions.actions, can), t, language, startAction),
    [can, t, language, startAction],
  );

  const contextItems = allowed(extensions.topbar, can);
  const statusItems = allowed(extensions.status, can);

  return (
    <div className="app" data-nav={navOpen ? "open" : "closed"} data-pending-action={pending?.action.key} data-goto={goToWaiting ? "waiting" : undefined}>
      <a className="skip-link" href="#main">
        {t("shell.skipToContent")}
      </a>
      <header className="topbar">
        {hasNavigation && (
          <button
            type="button"
            className="button ghost icon-button"
            aria-label={t("shell.nav.toggle")}
            aria-expanded={navOpen}
            aria-controls="navpane"
            aria-keyshortcuts={chordForAria(shellChords.toggleNavigation)}
            onClick={() => setNavOpen((o) => !o)}
          >
            <Icon name="menu" />
          </button>
        )}
        <Link to="/" className="brand" data-brand="">
          <BrandMark language={language} />
          <span className="visually-hidden">{t("shell.app.name")}</span>
        </Link>
        <span className="workspace-name" title={t("shell.workspace")}>
          {tenantName}
        </span>
        {contextItems.length > 0 && (
          <div className="topbar-context" role="group" aria-label={t("shell.topbar.context")}>
            {contextItems.map(({ key, component: Item }) => (
              <Item key={key} />
            ))}
          </div>
        )}
        <button
          type="button"
          className="palette-trigger"
          onClick={() => setDialog("palette")}
          title={t("shell.palette.open")}
          aria-keyshortcuts={chordForAria(shellChords.palette)}
          aria-haspopup="dialog"
        >
          <Icon name="search" />
          <span className="palette-trigger-text">{t("shell.palette.open")}</span>
          <span className="palette-trigger-keys">
            <Keys chord={shellChords.palette} />
          </span>
        </button>
        <div className="topbar-end">
          <LookControls only="theme" />
          <LanguageToggle />
          <button
            type="button"
            className="button ghost icon-button"
            aria-label={t("shell.topbar.help")}
            title={t("shell.topbar.help")}
            aria-keyshortcuts={chordForAria(shellChords.helpAnywhere)}
            onClick={() => setDialog("help")}
          >
            <Icon name="help" />
          </button>
          <button
            type="button"
            className="button ghost user-button"
            aria-label={t("shell.topbar.user", { name: userName })}
            aria-keyshortcuts={chordForAria(shellChords.preferences)}
            onClick={() => setDialog("preferences")}
          >
            <Icon name="user" />
            <span className="user-name">{userName}</span>
          </button>
          <button type="button" className="button ghost" aria-label={t("shell.signOut")} onClick={() => void signOut()}>
            <Icon name="signOut" />
            <span>{t("shell.signOut")}</span>
          </button>
        </div>
      </header>
      <div className="frame">
        <NavPane ref={navRef} menu={session.menu} path={path} open={navOpen} goTo={goTo} />
        <main id="main" ref={mainRef} tabIndex={-1} className="workspace">
          {path !== "/" && <Breadcrumbs entry={entry} titleKey={titleKey} />}
          {Screen ? (
            <PrintDocument
              screen
              language={language}
              numerals={numerals}
              title={t(titleKey)}
              issuer={tenantName}
              printedBy={userName}
              printedAt={printedAt}
            >
              <Screen key={navigationKey} />
            </PrintDocument>
          ) : route ? (
            <section className="empty-state" role="alert">
              <h1>{t("shell.noAccess.title")}</h1>
              <p>{t("shell.noAccess.body")}</p>
            </section>
          ) : (
            <section className="empty-state">
              <h1>{t("shell.notFound.title")}</h1>
              <p>
                <Link to="/">{t("shell.notFound.home")}</Link>
              </p>
            </section>
          )}
        </main>
        <ToastHost />
      </div>
      <footer className="statusbar">
        <span>{t("shell.status.signedInAs", { name: userName, workspace: session.tenant.code })}</span>
        {notice && (
          <span className="status-notice" role="status">
            {notice}
          </span>
        )}
        {pending?.action.pick && (
          <span className="status-notice" role="status" data-pick-prompt="">
            {t(pending.action.pick)}
          </span>
        )}
        {statusItems.map(({ key, component: Item }) => (
          <span key={key} className="status-item">
            <Item />
          </span>
        ))}
        {session.expiresAt && <span>{t("shell.status.sessionUntil", { time: format.dateTime(session.expiresAt) })}</span>}
        <span className="status-item status-look">
          <LookControls only="density" />
        </span>
        <span className="status-hints" aria-hidden="true">
          <Keys chord={shellChords.palette} /> {t("shell.status.commands")} · <Keys chord={shellChords.help} /> {t("shell.status.shortcuts")}
        </span>
      </footer>
      {goToWaiting && <GoToHint targets={goTo} />}
      {pending && (
        <PendingCommand
          key={pending.at}
          action={pending.action}
          record={pending.record}
          onDone={(ran, quiet) => {
            setPending(null);
            if (!ran && !quiet) setNotice(t("shell.palette.actionUnavailable", { action: pending.title ?? t(pending.action.labelKey) }));
          }}
        />
      )}
      {dialog === "palette" && (
        <CommandPalette
          screens={screens}
          actions={[...moduleActions, ...actions]}
          screen={route?.path}
          recent={recent}
          onOpenScreen={rememberScreen}
          onRecordAction={startRecordAction}
          onClose={close}
        />
      )}
      {dialog === "help" && <ShortcutHelp onClose={close} goTo={goTo} />}
      {dialog === "preferences" && <PreferencesDialog session={session} onClose={close} />}
    </div>
  );
}

/**
 * Runs a module action's screen command once its screen is open and offers it (a screen offers a
 * command only while its own checks allow the action: New branch only with a company to add it
 * to). A screen that does not offer it within a few seconds, or a move to another screen (the
 * user chose to stay with unsaved changes), runs nothing and says so.
 */
export function PendingCommand({ action, record, onDone }: { action: ModuleAction; record?: string; onDone: (ran: boolean, quiet?: boolean) => void }) {
  // A record action's command may be one the palette does not list (a panel shown, never hidden).
  const commands = useEveryCommand();
  const path = usePath();
  // Said once: it ran, or (only when it never ran) it did not.
  const finished = useRef(false);
  const report = useRef(onDone);
  report.current = onDone;
  const done = useRef((ran: boolean, quiet = false) => {
    if (finished.current) return;
    finished.current = true;
    report.current(ran, quiet);
  });
  // The first command, then (after it ran) the second one, if the action has one.
  const [stage, setStage] = useState<"first" | "then">("first");
  const wanted = stage === "first" ? action.command : action.then;
  const onScreen = splitPath(path).screen === action.path;
  // For a record action, only the command the chosen record's form registered (never the same
  // command of the record shown before it, while that one is still on screen).
  const command = onScreen ? commands.find((c) => c.id === wanted && (record === undefined || c.record === record) && (record !== undefined || c.palette !== false)) : undefined;
  useEffect(() => {
    if (!command || finished.current) return;
    // After the palette has closed and given the focus back, so the command keeps the focus it moves.
    const timer = window.setTimeout(() => {
      command.run();
      if (stage === "first" && action.then) setStage("then");
      else done.current(true);
    }, 0);
    return () => window.clearTimeout(timer);
  }, [command, stage, action.then]);
  // An action that asks for a record waits while its screen is shown, for as long as the user
  // takes to choose one; leaving the screen drops it without a word. Any other wait is short.
  const seenScreen = useRef(false);
  useEffect(() => {
    if (onScreen) seenScreen.current = true;
    else if (seenScreen.current && action.pick && stage === "first") done.current(false, true);
  }, [onScreen, action.pick, stage]);
  useEffect(() => {
    if (action.pick && stage === "first") return;
    const timer = window.setTimeout(() => done.current(false), commandWaitMs);
    return () => window.clearTimeout(timer);
  }, [action.pick, stage]);
  return null;
}
