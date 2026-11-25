import { useCallback, useEffect, useRef, useState } from "react";
import { api } from "../../kernel/api";
import { useI18n } from "../../kernel/i18n";
import { navigate } from "../../kernel/router";
import { useShortcut } from "../../kernel/shortcuts";
import { useLocalizedText } from "./Bell";
import { DateTimeText } from "./MailPage";
import { notificationsChanged, type NotificationRow } from "./types";

type Page = { items: NotificationRow[]; total: number; unread: number };

/**
 * Notifications: the caller's own, newest first, the unread ones in bold, searchable by their text. Enter opens one (the screen it is
 * about) and marks it read; Alt+J marks every one read. Each person's own: the endpoint lists nobody else's.
 */
export function InboxPage() {
  const { t, format } = useI18n();
  const text = useLocalizedText();
  const [page, setPage] = useState<Page | null>(null);
  const [search, setSearch] = useState("");
  const [onlyUnread, setOnlyUnread] = useState(false);
  const [take, setTake] = useState(50);
  const [reload, setReload] = useState(0);
  const [problem, setProblem] = useState<string | null>(null);
  const list = useRef<HTMLTableElement>(null);

  useEffect(() => {
    const controller = new AbortController();
    const timer = window.setTimeout(() => {
      const params = new URLSearchParams({ take: String(take) });
      if (search.trim()) params.set("search", search.trim());
      if (onlyUnread) params.set("unread", "true");
      api<Page>("GET", `/api/notifications/inbox?${params}`, undefined, { signal: controller.signal }).then(
        (answer) => {
          setPage(answer);
          setProblem(null);
        },
        (e) => {
          if (!controller.signal.aborted) setProblem(e instanceof Error ? e.message : String(e));
        },
      );
    }, search ? 200 : 0);
    return () => {
      controller.abort();
      window.clearTimeout(timer);
    };
  }, [search, onlyUnread, take, reload]);

  useEffect(() => {
    const again = () => setReload((n) => n + 1);
    window.addEventListener(notificationsChanged, again);
    return () => window.removeEventListener(notificationsChanged, again);
  }, []);

  const markAll = useCallback(async () => {
    await api("POST", "/api/notifications/inbox/read-all");
    window.dispatchEvent(new Event(notificationsChanged));
  }, []);
  useShortcut({ id: "notifications.markAll", chord: "Alt+KeyJ", labelKey: "notifications.markAll", keywordsKey: "notifications.markAllKeywords", groupKey: "notifications.shortcut.group", run: () => void markAll() });

  const openOne = (row: NotificationRow) => {
    if (!row.isRead) {
      api("POST", "/api/notifications/inbox/mark-read", { ids: [row.id] }).then(() => window.dispatchEvent(new Event(notificationsChanged)), () => undefined);
    }
    if (row.link) navigate(row.link);
  };
  const move = (event: React.KeyboardEvent) => {
    if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
    const buttons = [...(list.current?.querySelectorAll<HTMLButtonElement>("button.nt-row") ?? [])];
    const at = buttons.indexOf(document.activeElement as HTMLButtonElement);
    if (at < 0) return;
    event.preventDefault();
    buttons[Math.max(0, Math.min(buttons.length - 1, at + (event.key === "ArrowDown" ? 1 : -1)))]?.focus();
  };

  return (
    <div className="nt-list">
      <h1>{t("notifications.inbox.title")}</h1>
      <p className="muted" aria-live="polite">{page ? t("notifications.inbox.count", { count: page.total }) : t("notifications.loading")}</p>
      <div className="nt-tools">
        <input type="search" className="search" value={search} onChange={(e) => setSearch(e.target.value)} placeholder={t("notifications.inbox.search")} aria-label={t("notifications.inbox.search")} autoFocus />
        <label>
          <input type="checkbox" checked={onlyUnread} onChange={(e) => setOnlyUnread(e.target.checked)} /> {t("notifications.view.unread")}
        </label>
        <button type="button" className="button" onClick={() => void markAll()} title={t("notifications.markAllHint")} aria-keyshortcuts="Alt+J" disabled={!page || page.unread === 0}>
          {t("notifications.markAll")}
        </button>
      </div>
      {problem && (
        <div className="alert" role="alert">
          {problem}
        </div>
      )}
      {page && page.items.length === 0 && <p className="muted">{t("notifications.empty")}</p>}
      <table ref={list} className="nt-rows" aria-label={t("notifications.inbox.title")} onKeyDown={move}>
        <thead>
          <tr>
            <th scope="col">{t("notifications.column.title")}</th>
            <th scope="col">{t("notifications.column.body")}</th>
            <th scope="col">{t("notifications.column.createdAt")}</th>
          </tr>
        </thead>
        <tbody>
          {page?.items.map((n) => (
            <tr key={n.id} data-unread={!n.isRead}>
              <td>
                <button type="button" className="nt-row" data-unread={!n.isRead} onClick={() => openOne(n)}>
                  <span className="nt-item-title">{text(n.titleEn, n.titleAr)}</span>
                </button>
              </td>
              <td className="nt-item-body">{text(n.bodyEn, n.bodyAr)}</td>
              <td><DateTimeText value={n.createdAt} /></td>
            </tr>
          ))}
        </tbody>
      </table>
      {page && page.total > page.items.length && (
        <button type="button" className="button" onClick={() => setTake((n) => n + 50)}>
          {t("notifications.showMore", { shown: format.number(page.items.length), total: format.number(page.total) })}
        </button>
      )}
    </div>
  );
}
