import { useEffect, useState } from "react";
import { api, ApiError } from "../../kernel/api";
import { useI18n } from "../../kernel/i18n";
import { useSession } from "../../kernel/session";
import { toast } from "../../kernel/ui";
import type { Preference } from "./types";

/**
 * Notification settings: each kind of notification with whether the person gets it in the app (the bell) and by e-mail.
 * A choice saves as it is made. The kinds that carry an invitation or a password reset are required: they always go by e-mail.
 */
export function PreferencesPage() {
  const { t, language } = useI18n();
  const { can } = useSession();
  const [rows, setRows] = useState<Preference[] | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const mayChange = can("notifications.preferences.update");
  useEffect(() => {
    const controller = new AbortController();
    api<Preference[]>("GET", "/api/notifications/preferences", undefined, { signal: controller.signal }).then(setRows, (e) => setProblem(e instanceof Error ? e.message : String(e)));
    return () => controller.abort();
  }, []);
  const change = async (row: Preference, what: "inApp" | "email", value: boolean) => {
    setProblem(null);
    try {
      const next = await api<Preference[]>("PUT", "/api/notifications/preferences", { preferences: [{ kind: row.kind, inApp: what === "inApp" ? value : row.inApp, email: what === "email" ? value : row.email }] });
      setRows(next);
      toast(t("notifications.prefs.saved"), "success");
    } catch (e) {
      setProblem(e instanceof ApiError || e instanceof Error ? e.message : String(e));
    }
  };
  return (
    <section className="page" aria-labelledby="nt-prefs-title">
      <h1 id="nt-prefs-title">{t("notifications.prefs.title")}</h1>
      <p className="muted">{t("notifications.prefs.intro")}</p>
      {problem && (
        <div className="alert" role="alert">
          {problem}
        </div>
      )}
      {rows && (
        <table className="nt-prefs">
          <thead>
            <tr>
              <th scope="col">{t("notifications.prefs.kind")}</th>
              <th scope="col">{t("notifications.prefs.inApp")}</th>
              <th scope="col">{t("notifications.prefs.email")}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((r) => {
              const name = language === "ar" ? r.nameAr || r.nameEn : r.nameEn || r.nameAr;
              const description = language === "ar" ? r.descriptionAr || r.descriptionEn : r.descriptionEn || r.descriptionAr;
              return (
                <tr key={r.kind}>
                  <th scope="row">
                    {name}
                    {description && <div className="muted">{description}</div>}
                    {r.required && <div className="muted">{t("notifications.prefs.required")}</div>}
                  </th>
                  <td className="nt-check">
                    {r.hasInApp ? (
                      <input type="checkbox" aria-label={`${name}: ${t("notifications.prefs.inApp")}`} checked={r.inApp} disabled={!mayChange || r.required} onChange={(e) => void change(r, "inApp", e.target.checked)} />
                    ) : (
                      <span className="muted" aria-label={t("notifications.prefs.noInApp")}>
                        –
                      </span>
                    )}
                  </td>
                  <td className="nt-check">
                    <input type="checkbox" aria-label={`${name}: ${t("notifications.prefs.email")}`} checked={r.email} disabled={!mayChange || r.required} onChange={(e) => void change(r, "email", e.target.checked)} />
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
    </section>
  );
}
