import { useState } from "react";
import { api } from "../../kernel/api";
import { FormSection, RecordForm, type RecordNavigation } from "../../kernel/forms/RecordForm";
import { useRecordPanel } from "../../kernel/forms/recordPanel";
import { useRecordForm } from "../../kernel/forms/useRecordForm";
import { useI18n } from "../../kernel/i18n";
import { ListView } from "../../kernel/lists/ListView";
import { useSession } from "../../kernel/session";
import { DateTime, DeliveryBadge } from "./parts";
import type { DeliveryStatus, Delivery } from "./types";

/**
 * The webhook delivery log: every event sent to every address, with the open delivery beside it: the JSON sent and
 * each try (when, how long, the status and the first part of the answer). A finished delivery can be sent again.
 */
export function DeliveriesPage() {
  const { can } = useSession();
  const panel = useRecordPanel(false);
  return (
    <div className="ig-list">
      <ListView
        listKey="integrations.deliveries"
        titleKey="integrations.deliveries.title"
        countKey="integrations.deliveries.count"
        searchPlaceholderKey="integrations.deliveries.search"
        can={can}
        openOnClick
        reloadKey={panel.reload}
        openId={panel.openId}
        onOpenIdChange={panel.onOpenIdChange}
        renderRecord={(id, close, nav) => <DeliveryForm key={panel.formKey} id={id} nav={nav} onChanged={panel.saved} onClose={close} />}
        renderCell={{
          eventType: (r) => (
            <span>
              {String(r.eventLabel ?? r.eventType ?? "")}{" "}
              <span className="ig-key" dir="ltr" translate="no">
                {String(r.eventType ?? "")}
              </span>
            </span>
          ),
          deliveryStatus: (r) => <DeliveryBadge status={r.deliveryStatus as DeliveryStatus} />,
        }}
      />
    </div>
  );
}

type Draft = Record<string, never>;

function DeliveryForm({ id, nav, onChanged, onClose }: { id: string; nav?: RecordNavigation; onChanged: (id: string) => void; onClose: () => void }) {
  const { t } = useI18n();
  const [problem, setProblem] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const form = useRecordForm<Delivery, Draft>(
    {
      load: (signal) => api<Delivery>("GET", `/api/integrations/deliveries/${id}`, undefined, { signal }),
      initial: () => ({}),
      canEdit: false,
      save: async (_draft, delivery) => delivery as Delivery,
    },
    id,
  );
  const delivery = form.record;
  const payloadText = delivery ? JSON.stringify(delivery.payload, null, 2) : "";

  async function replay() {
    if (!delivery) return;
    setBusy(true);
    setProblem(null);
    try {
      const replayed = await api<{ deliveryId: string }>("POST", `/api/integrations/deliveries/${delivery.id}/replay`);
      onChanged(replayed.deliveryId);
    } catch (error) {
      setProblem(error instanceof Error ? error.message : String(error));
    } finally {
      setBusy(false);
    }
  }

  return (
    <RecordForm
      form={form}
      record={{ type: "integrations.webhook_delivery_log", id }}
      label={t("integrations.delivery.form")}
      title={delivery ? delivery.eventLabel : t("integrations.delivery.form")}
      subtitle={delivery ? <DeliveryBadge status={delivery.deliveryStatus} /> : undefined}
      readOnlyReason={t("integrations.delivery.readOnly")}
      onClose={onClose}
      nav={nav}
      actions={
        delivery?.canReplay && (
          <button type="button" className="button primary" disabled={busy} onClick={() => void replay()} title={t("integrations.delivery.replayHint")}>
            {t("integrations.delivery.replay")}
          </button>
        )
      }
    >
      {problem && (
        <div className="alert" role="alert">
          {problem}
        </div>
      )}
      {delivery && (
        <>
          <FormSection title={t("integrations.delivery.general")}>
            <dl className="ig-facts">
              <dt>{t("integrations.delivery.subscription")}</dt>
              <dd>{delivery.subscriptionName ? <bdi>{delivery.subscriptionName}</bdi> : "—"}</dd>
              <dt>{t("integrations.delivery.event")}</dt>
              <dd dir="ltr" translate="no">{delivery.eventType}</dd>
              <dt>{t("integrations.delivery.eventId")}</dt>
              <dd dir="ltr" className="num" translate="no">{delivery.eventId}</dd>
              <dt>{t("integrations.delivery.createdAt")}</dt>
              <dd><DateTime value={delivery.createdAt} /></dd>
              <dt>{t("integrations.delivery.deliveredAt")}</dt>
              <dd>{delivery.deliveredAt ? <DateTime value={delivery.deliveredAt} /> : t("integrations.delivery.notYet")}</dd>
              {delivery.nextAttemptAt && (
                <>
                  <dt>{t("integrations.delivery.nextAttemptAt")}</dt>
                  <dd><DateTime value={delivery.nextAttemptAt} /></dd>
                </>
              )}
              {delivery.replayOf && (
                <>
                  <dt>{t("integrations.delivery.replayOf")}</dt>
                  <dd dir="ltr" className="num" translate="no">{delivery.replayOf}</dd>
                </>
              )}
            </dl>
          </FormSection>
          <FormSection title={t("integrations.delivery.payload")}>
            <textarea
              key={delivery.id}
              className="ig-code ig-code-field"
              dir="ltr"
              readOnly
              rows={Math.min(14, Math.max(3, payloadText.split("\n").length))}
              value={payloadText}
              aria-label={t("integrations.delivery.payload")}
            />
          </FormSection>
          <FormSection title={t("integrations.delivery.attempts")}>
            {delivery.attempts.length === 0 ? (
              <p className="ig-hint">{t("integrations.delivery.noAttempts")}</p>
            ) : (
              <table className="ig-table">
                <thead>
                  <tr>
                    <th>{t("integrations.attempt.number")}</th>
                    <th>{t("integrations.attempt.startedAt")}</th>
                    <th>{t("integrations.attempt.status")}</th>
                    <th>{t("integrations.attempt.duration")}</th>
                    <th>{t("integrations.attempt.answer")}</th>
                  </tr>
                </thead>
                <tbody>
                  {delivery.attempts.map((a) => (
                    <tr key={a.number}>
                      <td className="num">{a.number}</td>
                      <td><DateTime value={a.startedAt} /></td>
                      <td dir="ltr">{a.statusCode ?? (a.error ? t(`integrations.error.${a.error}`) : "—")}</td>
                      <td className="num">{t("integrations.attempt.ms", { count: a.durationMs })}</td>
                      <td dir="ltr" className="ig-excerpt">{a.responseExcerpt}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </FormSection>
        </>
      )}
    </RecordForm>
  );
}
