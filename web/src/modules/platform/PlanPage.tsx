import { useEffect, useState } from "react";
import { api } from "../../kernel/api";
import { useI18n } from "../../kernel/i18n";
import { SkeletonRows } from "../../kernel/ui";

type ModuleRow = { name: string; nameEn: string; nameAr: string; core: boolean; on: boolean; requires: string[] };
type LimitRow = { limit: string; max: number | null; used: number };
type Licence = { id: string; holder: string; validUntil: string; graceDays: number; expired: boolean; writesStopped: boolean };
type Plan = {
  planKey: string;
  nameEn: string;
  nameAr: string;
  state: string;
  source: string;
  modules: string[];
  limits: LimitRow[];
  licence: Licence | null;
  retentionUntil: string | null;
};

/** Bytes as gigabytes with two decimals, as a decimal string (whole-number arithmetic: no floating point). */
function gigabytes(bytes: number): string {
  const hundredths = (BigInt(Math.round(bytes)) * 100n) / 1073741824n;
  return `${hundredths / 100n}.${String(hundredths % 100n).padStart(2, "0")}`;
}

/** The workspace's modules, its plan and its use against the plan's limits (read only: an operator changes them). */
export function PlanPage() {
  const { t, language, format } = useI18n();
  const [modules, setModules] = useState<ModuleRow[] | null>(null);
  const [plan, setPlan] = useState<Plan | null>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    void Promise.all([
      api<{ modules: ModuleRow[] }>("GET", "/api/platform/modules", undefined, { signal: controller.signal }),
      api<Plan>("GET", "/api/platform/plan", undefined, { signal: controller.signal }),
    ])
      .then(([m, p]) => {
        setModules(m.modules);
        setPlan(p);
      })
      .catch(() => {
        if (!controller.signal.aborted) setFailed(true);
      });
    return () => controller.abort();
  }, []);

  if (failed) return <p role="alert">{t("platform.plan.failed")}</p>;
  if (!modules || !plan) return <SkeletonRows label={t("platform.plan.loading")} />;
  const name = (m: { nameEn: string; nameAr: string }) => (language === "ar" ? m.nameAr : m.nameEn);
  const amount = (limit: string, value: number) => (limit === "storage" ? t("platform.limit.storageValue", { size: format.decimal(gigabytes(value), 2) }) : format.number(value));
  const switchable = modules.filter((m) => !m.core);
  const core = modules.filter((m) => m.core);

  return (
    <section>
      <div className="screen-header">
        <h1>{t("platform.plan.title")}</h1>
      </div>
      <dl className="facts">
        <dt>{t("platform.plan.name")}</dt>
        <dd>{plan.source === "licence" ? t("platform.plan.fromLicence") : name(plan)}</dd>
        <dt>{t("platform.plan.state")}</dt>
        <dd>{t(`platform.state.${plan.state}`)}</dd>
        {plan.retentionUntil && (
          <>
            <dt>{t("platform.plan.retentionUntil")}</dt>
            <dd>{format.date(plan.retentionUntil)}</dd>
          </>
        )}
        {plan.licence && (
          <>
            <dt>{t("platform.licence.id")}</dt>
            <dd dir="ltr">{plan.licence.id}</dd>
            <dt>{t("platform.licence.validUntil")}</dt>
            <dd>{format.date(plan.licence.validUntil)}</dd>
            <dt>{t("platform.licence.grace")}</dt>
            <dd>{t("platform.licence.graceDays", { count: plan.licence.graceDays })}</dd>
            {plan.licence.writesStopped && (
              <>
                <dt>{t("platform.licence.status")}</dt>
                <dd role="alert">{t("platform.licence.writesStopped")}</dd>
              </>
            )}
          </>
        )}
      </dl>

      <table className="grid">
        <caption>{t("platform.limits.title")}</caption>
        <thead>
          <tr>
            <th scope="col">{t("platform.limits.limit")}</th>
            <th scope="col">{t("platform.limits.used")}</th>
            <th scope="col">{t("platform.limits.max")}</th>
          </tr>
        </thead>
        <tbody>
          {plan.limits.map((l) => (
            <tr key={l.limit}>
              <td>{t(`platform.limit.${l.limit}`)}</td>
              <td>{amount(l.limit, l.used)}</td>
              <td>{l.max === null ? t("platform.limits.none") : amount(l.limit, l.max)}</td>
            </tr>
          ))}
        </tbody>
      </table>

      <table className="grid">
        <caption>{t("platform.modules.title")}</caption>
        <thead>
          <tr>
            <th scope="col">{t("platform.modules.module")}</th>
            <th scope="col">{t("platform.modules.state")}</th>
          </tr>
        </thead>
        <tbody>
          {[...switchable, ...core].map((m) => (
            <tr key={m.name}>
              <td>{name(m)}</td>
              <td>{m.core ? t("platform.modules.core") : m.on ? t("platform.modules.on") : t("platform.modules.off")}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <p className="muted">{t("platform.plan.operatorNote")}</p>
    </section>
  );
}
