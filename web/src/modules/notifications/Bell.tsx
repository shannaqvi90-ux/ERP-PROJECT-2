import { useCallback, useEffect, useRef, useState } from "react";
import { api } from "../../kernel/api";
import { Icon } from "../../kernel/icons";
import { useI18n } from "../../kernel/i18n";
import { Link, navigate } from "../../kernel/router";
import { useShortcut } from "../../kernel/shortcuts";
import { notificationsChanged, type ListPage, type NotificationRow } from "./types";

/** How often the bell asks for the unread count again while the page is on screen. */
const pollMilliseconds = 60_000;

/** The notification's text in the screen's language, falling back to the other one. */
export function useLocalizedText() {
  const { language } = useI18n();
  return (en: string | null | undefined, ar: string | null | undefined) => (language === "ar" ? ar || en || "" : en || ar || "");
}

/**
 * The bell in the top bar: the number of unread notifications and, opened (Alt+U, or a click), the latest ones.
 * Arrow keys move through them, Enter opens one (and marks it read), Escape closes the menu. The list is the Notifications
 * screen's own, a link away.
 */
export function NotificationBell() {
  const { t, format } = useI18n();
  const text = useLocalizedText();
  const [count, setCount] = useState(0);
  const [open, setOpen] = useState(false);
  const [items, setItems] = useState<NotificationRow[] | null>(null);
  const [active, setActive] = useState(0);
  const root = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);

  const refreshCount = useCallback(() => {
    api<{ count: number }>("GET", "/api/notifications/inbox/unread-count").then((r) => setCount(r.count), () => undefined);
  }, []);
  useEffect(() => {
    refreshCount();
    const timer = window.setInterval(() => {
      if (!document.hidden) refreshCount();
    }, pollMilliseconds);
    window.addEventListener(notificationsChanged, refreshCount);
    return () => {
      window.clearInterval(timer);
      window.removeEventListener(notificationsChanged, refreshCount);
    };
  }, [refreshCount]);

  useEffect(() => {
    if (!open) return;
    const controller = new AbortController();
    setItems(null);
    api<ListPage<NotificationRow>>("GET", "/api/notifications/inbox?take=8", undefined, { signal: controller.signal }).then((page) => {
      setItems(page.items);
      setActive(0);
    }, () => setItems([]));
    return () => controller.abort();
  }, [open]);

  useEffect(() => {
    if (!open) return;
    const away = (event: MouseEvent) => {
      if (root.current && !root.current.contains(event.target as Node)) setOpen(false);
    };
    document.addEventListener("mousedown", away);
    return () => document.removeEventListener("mousedown", away);
  }, [open]);

  useShortcut({ id: "notifications.bell", chord: "Alt+KeyU", labelKey: "notifications.bell.open", keywordsKey: "notifications.bell.keywords", groupKey: "notifications.shortcut.group", run: () => setOpen((o) => !o) });

  const openOne = (row: NotificationRow) => {
    setOpen(false);
    if (!row.isRead) {
      api("POST", "/api/notifications/inbox/mark-read", { ids: [row.id] }).then(() => window.dispatchEvent(new Event(notificationsChanged)), () => undefined);
    }
    navigate(row.link ?? "/notifications/inbox");
  };
  const markAll = () => {
    api("POST", "/api/notifications/inbox/read-all").then(() => {
      setItems((list) => list && list.map((n) => ({ ...n, isRead: true })));
      window.dispatchEvent(new Event(notificationsChanged));
    }, () => undefined);
  };
  const onKeyDown = (event: React.KeyboardEvent) => {
    if (event.key === "Escape") {
      event.stopPropagation();
      setOpen(false);
      button.current?.focus();
    } else if (items && items.length > 0 && (event.key === "ArrowDown" || event.key === "ArrowUp")) {
      event.preventDefault();
      setActive((a) => (event.key === "ArrowDown" ? Math.min(items.length - 1, a + 1) : Math.max(0, a - 1)));
    } else if (event.key === "Enter" && items?.[active] && (event.target as HTMLElement).tagName !== "A") {
      event.preventDefault();
      openOne(items[active]!);
    }
  };
  const shown = count > 99 ? "99+" : format.number(count);
  return (
    <div className="nt-bell" ref={root} onKeyDown={onKeyDown}>
      <button
        ref={button}
        type="button"
        className="nt-bell-button"
        aria-haspopup="true"
        aria-expanded={open}
        aria-keyshortcuts="Alt+U"
        aria-label={count > 0 ? t("notifications.bell.unread", { count: format.number(count) }) : t("notifications.bell.none")}
        title={t("notifications.bell.hint")}
        onClick={() => setOpen((o) => !o)}
      >
        <Icon name="bell" />
        {count > 0 && (
          <span className="nt-bell-count" aria-hidden="true">
            {shown}
          </span>
        )}
      </button>
      {open && (
        <div className="nt-menu" role="menu" aria-label={t("notifications.bell.title")}>
          <div className="nt-menu-head">
            <strong>{t("notifications.bell.title")}</strong>
            <button type="button" className="button" onClick={markAll} disabled={count === 0}>
              {t("notifications.markAll")}
            </button>
          </div>
          {items === null && <p className="nt-empty">{t("notifications.loading")}</p>}
          {items?.length === 0 && <p className="nt-empty">{t("notifications.empty")}</p>}
          {items && items.length > 0 && (
            <ul>
              {items.map((n, i) => (
                <li key={n.id}>
                  <button type="button" role="menuitem" className="nt-item" data-unread={!n.isRead} data-active={i === active} autoFocus={i === 0} onClick={() => openOne(n)} onMouseEnter={() => setActive(i)}>
                    <span className="nt-item-title">{text(n.titleEn, n.titleAr)}</span>
                    <span className="nt-item-body">{text(n.bodyEn, n.bodyAr)}</span>
                  </button>
                </li>
              ))}
            </ul>
          )}
          <p className="nt-menu-head">
            <Link to="/notifications/inbox" onClick={() => setOpen(false)}>
              {t("notifications.seeAll")}
            </Link>
            <Link to="/notifications/preferences" onClick={() => setOpen(false)}>
              {t("notifications.settings")}
            </Link>
          </p>
        </div>
      )}
    </div>
  );
}
