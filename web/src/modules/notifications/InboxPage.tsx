import { useCallback, useState } from "react";
import { api } from "../../kernel/api";
import { useI18n } from "../../kernel/i18n";
import { ListView } from "../../kernel/lists/ListView";
import { navigate } from "../../kernel/router";
import { useSession } from "../../kernel/session";
import { useShortcut } from "../../kernel/shortcuts";
import { DateTimeText } from "./MailPage";
import { notificationsChanged } from "./types";

/**
 * Notifications: the caller's own, newest first, searchable by their text, with the unread ones in bold. Enter opens one
 * (the screen it is about) and marks it read; Alt+J marks every one read.
 */
export function InboxPage() {
  const { t, language } = useI18n();
  const { can } = useSession();
  const [reload, setReload] = useState(0);
  const markAll = useCallback(async () => {
    await api("POST", "/api/notifications/inbox/read-all");
    window.dispatchEvent(new Event(notificationsChanged));
    setReload((n) => n + 1);
  }, []);
  useShortcut({ id: "notifications.markAll", chord: "Alt+KeyJ", labelKey: "notifications.markAll", keywordsKey: "notifications.markAllKeywords", groupKey: "notifications.shortcut.group", run: () => void markAll() });
  return (
    <div className="nt-list">
      <ListView
        listKey="notifications.inbox"
        titleKey="notifications.inbox.title"
        countKey="notifications.inbox.count"
        searchPlaceholderKey="notifications.inbox.search"
        can={can}
        reloadKey={reload}
        onOpen={(row) => {
          const id = String(row.id);
          if (!row.isRead) {
            api("POST", "/api/notifications/inbox/mark-read", { ids: [id] }).then(() => {
              window.dispatchEvent(new Event(notificationsChanged));
              setReload((n) => n + 1);
            }, () => undefined);
          }
          if (typeof row.link === "string" && row.link) navigate(row.link);
        }}
        actions={
          <button type="button" className="button" onClick={() => void markAll()} title={t("notifications.markAllHint")} aria-keyshortcuts="Alt+J">
            {t("notifications.markAll")}
          </button>
        }
        renderCell={{
          titleEn: (r) => {
            const text = language === "ar" ? String(r.titleAr || r.titleEn) : String(r.titleEn || r.titleAr);
            return r.isRead ? <span>{text}</span> : <strong>{text}</strong>;
          },
          bodyEn: (r) => (language === "ar" ? String(r.bodyAr || r.bodyEn) : String(r.bodyEn || r.bodyAr)),
          notificationKind: (r) => <span dir="ltr">{String(r.notificationKind ?? "")}</span>,
          createdAt: (r) => <DateTimeText value={r.createdAt as string} />,
        }}
      />
    </div>
  );
}
