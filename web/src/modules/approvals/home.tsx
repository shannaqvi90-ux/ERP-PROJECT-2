import { useEffect, useState } from "react";
import { api } from "../../kernel/api";
import { HomeCard } from "../../kernel/home";
import { useI18n } from "../../kernel/i18n";
import { Link, recordPath } from "../../kernel/router";
import { approvalsChanged, type ListPage, type RequestRow } from "./types";

/** Home card: what waits for the user's approval, the longest waiting first, each a link that opens the request ready to decide. */
export function ApprovalsHomeCard() {
  const { language, t } = useI18n();
  const [items, setItems] = useState<RequestRow[]>([]);
  useEffect(() => {
    const controller = new AbortController();
    const read = () => api<ListPage<RequestRow>>("GET", "/api/approvals/inbox?take=3", undefined, { signal: controller.signal }).then((p) => setItems(p.items), () => undefined);
    void read();
    window.addEventListener(approvalsChanged, read);
    return () => {
      controller.abort();
      window.removeEventListener(approvalsChanged, read);
    };
  }, []);
  return (
    <div>
      <HomeCard
        titleKey="approvals.home.title"
        figures={[{ key: "approvals.waiting", labelKey: "approvals.home.waiting", endpoint: "/api/approvals/inbox", path: "/approvals/inbox", attention: true, actPermission: "approvals.requests.decide", urgency: 20 }]}
        action={{ labelKey: "approvals.home.open", path: "/approvals/inbox" }}
      />
      {items.length > 0 && (
        <ul className="ap-home-items" aria-label={t("approvals.home.waitingList")}>
          {items.map((r) => (
            <li key={r.id}>
              <Link to={recordPath("/approvals/inbox", r.id)}>
                <bdi>{language === "ar" ? r.recordTitleAr || r.recordTitleEn : r.recordTitleEn || r.recordTitleAr}</bdi>
              </Link>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
