import { useEffect, useMemo, useRef, useState } from "react";
import { api } from "../../kernel/api";
import { BooleanField, TextField } from "../../kernel/forms/fields";
import { FormSection, RecordForm, type RecordNavigation } from "../../kernel/forms/RecordForm";
import { newRecord, useRecordPanel } from "../../kernel/forms/recordPanel";
import { useRecordForm, type FormErrors } from "../../kernel/forms/useRecordForm";
import { useI18n } from "../../kernel/i18n";
import { ListView } from "../../kernel/lists/ListView";
import { navigate } from "../../kernel/router";
import { useSession } from "../../kernel/session";
import { useShortcut } from "../../kernel/shortcuts";
import type { Webhook, WebhookEvent, WebhookSecret } from "./types";

/**
 * Webhooks: the workspace's registered https addresses with the open one beside it. Alt+N registers one: a name,
 * the address and the events it wants. The signing secret is shown once, above the list, when the webhook is made
 * and each time it is rotated. An open webhook can send a test event, rotate its secret or be removed.
 */
export function WebhooksPage() {
  const { t } = useI18n();
  const { can } = useSession();
  const panel = useRecordPanel(can("integrations.webhooks.create"));
  const [secret, setSecret] = useState<WebhookSecret | null>(null);
  const latest = useRef({ startNew: panel.startNew });
  latest.current = { startNew: panel.startNew };
  useShortcut({
    id: "integrations.webhooks.new",
    chord: "Alt+KeyN",
    labelKey: "integrations.webhook.new",
    keywordsKey: "integrations.action.newWebhookKeywords",
    groupKey: "integrations.shortcut.group",
    enabled: Boolean(panel.startNew),
    run: () => latest.current.startNew?.(),
  });
  return (
    <div className="ig-list">
      {secret && <WebhookSecretNotice secret={secret} onDone={() => setSecret(null)} />}
      <ListView
        listKey="integrations.webhooks"
        titleKey="integrations.webhooks.title"
        countKey="integrations.webhooks.count"
        searchPlaceholderKey="integrations.webhooks.search"
        can={can}
        openOnClick
        reloadKey={panel.reload}
        openId={panel.openId}
        onOpenIdChange={panel.onOpenIdChange}
        renderRecord={(id, close, nav) => (
          <WebhookForm key={panel.formKey} id={id === newRecord ? null : id} nav={nav} onSaved={panel.saved} onClose={close} onSecret={setSecret} />
        )}
        actions={
          panel.startNew && (
            <button type="button" className="button primary" onClick={panel.startNew} title={t("integrations.webhook.newHint")} aria-keyshortcuts="Alt+N">
              {t("integrations.webhook.new")}
            </button>
          )
        }
        renderCell={{ webhookUrl: (r) => <span dir="ltr">{String(r.webhookUrl ?? "")}</span> }}
      />
    </div>
  );
}

function WebhookSecretNotice({ secret, onDone }: { secret: WebhookSecret; onDone: () => void }) {
  const { t } = useI18n();
  const [copied, setCopied] = useState(false);
  const ref = useRef<HTMLButtonElement>(null);
  useEffect(() => ref.current?.focus(), []);
  async function copy() {
    try {
      await navigator.clipboard.writeText(secret.secret);
      setCopied(true);
    } catch {
      setCopied(false);
    }
  }
  return (
    <div className="ig-secret" role="alert">
      <p>{t("integrations.webhook.secretOnce", { name: secret.webhook.webhookName })}</p>
      <code dir="ltr" className="ig-secret-value" data-testid="webhook-secret">
        {secret.secret}
      </code>
      <div className="ig-row">
        <button type="button" className="button primary" ref={ref} onClick={() => void copy()}>
          {copied ? t("integrations.token.copied") : t("integrations.token.copy")}
        </button>
        <button type="button" className="button" onClick={onDone}>
          {t("integrations.token.done")}
        </button>
      </div>
    </div>
  );
}

type Draft = { webhookName: string; url: string; events: string[]; isActive: boolean };

function WebhookForm({ id, nav, onSaved, onClose, onSecret }: { id: string | null; nav?: RecordNavigation; onSaved: (id: string) => void; onClose: () => void; onSecret: (secret: WebhookSecret) => void }) {
  const { t } = useI18n();
  const { can } = useSession();
  const [events, setEvents] = useState<WebhookEvent[]>([]);
  const [problem, setProblem] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const form = useRecordForm<Webhook, Draft>(
    {
      load: id === null ? undefined : (signal) => api<Webhook>("GET", `/api/integrations/webhooks/${id}`, undefined, { signal }),
      initial: (w) => ({ webhookName: w?.webhookName ?? "", url: w?.url ?? "https://", events: w?.events ?? [], isActive: w?.isActive ?? true }),
      canEdit: id === null ? can("integrations.webhooks.create") : can("integrations.webhooks.update"),
      validate: (draft): FormErrors => (draft.events.length === 0 ? { events: [t("integrations.webhook.eventsNeeded")] } : {}),
      save: async (draft, webhook) => {
        const body = { webhookName: draft.webhookName.trim() || null, url: draft.url.trim() || null, events: draft.events, isActive: draft.isActive };
        if (webhook === null) {
          const created = await api<WebhookSecret>("POST", "/api/integrations/webhooks", body);
          onSecret(created);
          return created.webhook;
        }
        return api<Webhook>("PUT", `/api/integrations/webhooks/${webhook.id}`, { ...body, version: webhook.version });
      },
      onSaved: (saved) => onSaved(saved.id),
    },
    id,
  );
  useEffect(() => {
    const controller = new AbortController();
    api<WebhookEvent[]>("GET", "/api/integrations/webhooks/events", undefined, { signal: controller.signal }).then(setEvents, () => undefined);
    return () => controller.abort();
  }, []);
  const webhook = form.record;
  const chosen = useMemo(() => new Set(form.draft.events), [form.draft.events]);
  const toggle = (key: string) => {
    const next = new Set(chosen);
    if (next.has(key)) next.delete(key);
    else next.add(key);
    form.set("events")([...next].sort());
  };

  async function run(action: () => Promise<void>) {
    setBusy(true);
    setProblem(null);
    setNotice(null);
    try {
      await action();
    } catch (error) {
      setProblem(error instanceof Error ? error.message : String(error));
    } finally {
      setBusy(false);
    }
  }
  const rotate = () =>
    run(async () => {
      if (!webhook) return;
      const rotated = await api<WebhookSecret>("POST", `/api/integrations/webhooks/${webhook.id}/rotate-secret`);
      form.adopt(rotated.webhook);
      onSecret(rotated);
    });
  const ping = () =>
    run(async () => {
      if (!webhook) return;
      await api<{ deliveryId: string }>("POST", `/api/integrations/webhooks/${webhook.id}/ping`);
      setNotice(t("integrations.webhook.pingSent"));
    });
  const remove = () =>
    run(async () => {
      if (!webhook) return;
      await api<void>("DELETE", `/api/integrations/webhooks/${webhook.id}`);
      onSaved(webhook.id);
      onClose();
    });

  return (
    <RecordForm
      form={form}
      record={{ type: "integrations.webhook_subscriptions", id }}
      label={t("integrations.webhook.form")}
      title={webhook ? webhook.webhookName : t("integrations.webhook.new")}
      saveLabel={webhook ? undefined : t("integrations.webhook.register")}
      onClose={onClose}
      nav={nav}
      actions={
        webhook && (
          <>
            {webhook.canUpdate && webhook.isActive && (
              <button type="button" className="button" disabled={busy || form.dirty} onClick={() => void ping()} title={t("integrations.webhook.pingHint")}>
                {t("integrations.webhook.ping")}
              </button>
            )}
            {webhook.canUpdate && (
              <button type="button" className="button" disabled={busy || form.dirty} onClick={() => void rotate()} title={t("integrations.webhook.rotateHint")}>
                {t("integrations.webhook.rotate")}
              </button>
            )}
            <button type="button" className="button" onClick={() => navigate(`/integrations/deliveries?filter=${encodeURIComponent(`subscriptionId eq '${webhook.id}'`)}`)}>
              {t("integrations.webhook.deliveries")}
            </button>
            {webhook.canDelete && !confirmDelete && (
              <button type="button" className="button danger" disabled={busy} onClick={() => setConfirmDelete(true)}>
                {t("integrations.webhook.delete")}
              </button>
            )}
          </>
        )
      }
    >
      {confirmDelete && (
        <p className="ig-confirm" role="alert">
          {t("integrations.webhook.deleteConfirm")}
          <button type="button" className="button danger" disabled={busy} autoFocus onClick={() => void remove()}>
            {t("integrations.webhook.deleteYes")}
          </button>
          <button type="button" className="button" onClick={() => setConfirmDelete(false)}>
            {t("integrations.webhook.cancel")}
          </button>
        </p>
      )}
      {problem && (
        <div className="alert" role="alert">
          {problem}
        </div>
      )}
      {notice && (
        <div className="notice" role="status">
          {notice}
        </div>
      )}
      <FormSection title={t("integrations.webhook.general")}>
        <TextField field={form.bind("webhookName")} label={t("integrations.webhook.name")} maxLength={120} autoFocus={id === null} />
        <TextField field={form.bind("url")} label={t("integrations.webhook.url")} dir="ltr" maxLength={500} hint={t("integrations.webhook.urlHint")} />
        <BooleanField field={form.bind("isActive")} label={t("integrations.webhook.active")} />
      </FormSection>
      <FormSection title={t("integrations.webhook.events")}>
        <div className="ig-choice" data-field="events">
          {(form.errors.events ?? []).map((e) => (
            <p key={e} className="field-error" role="alert">
              {e}
            </p>
          ))}
          {events.map((event) => (
            <label key={event.key} className={event.canSubscribe || chosen.has(event.key) ? "ig-check" : "ig-check ig-disabled"} title={event.canSubscribe ? event.key : t("integrations.webhook.eventNotAllowed")}>
              <input type="checkbox" checked={chosen.has(event.key)} disabled={form.readOnly || (!event.canSubscribe && !chosen.has(event.key))} onChange={() => toggle(event.key)} /> {event.label}{" "}
              <span className="ig-key" dir="ltr">
                {event.key}
              </span>
            </label>
          ))}
        </div>
        <p className="ig-hint">{t("integrations.webhook.eventsHint")}</p>
      </FormSection>
    </RecordForm>
  );
}
