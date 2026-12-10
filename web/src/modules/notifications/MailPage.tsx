import { useEffect, useState } from "react";
import { api } from "../../kernel/api";
import { FormSection, RecordForm } from "../../kernel/forms/RecordForm";
import { TextField } from "../../kernel/forms/fields";
import { useRecordForm, type FieldBinding } from "../../kernel/forms/useRecordForm";
import { useI18n } from "../../kernel/i18n";
import { ListView } from "../../kernel/lists/ListView";
import { useSession } from "../../kernel/session";
import type { Mail } from "./types";

export function DateTimeText({ value }: { value: string | null | undefined }) {
  const { formatDateTime } = useI18n();
  return <span>{value ? formatDateTime(value) : ""}</span>;
}

/**
 * Sent e-mail: what the workspace sent, to whom and when, with the text. Nothing leaves the machine while the local mail
 * catcher is the mail service (the notice says so). Only people who may open the catcher see it: a message can hold a one-time set-up code.
 */
export function MailPage() {
  const { t } = useI18n();
  const { can } = useSession();
  return (
    <div className="nt-list">
      <p className="muted nt-catcher" role="note">
        {t("notifications.mail.catcherNotice")}
      </p>
      <ListView
        listKey="notifications.mail"
        titleKey="notifications.mail.title"
        countKey="notifications.mail.count"
        searchPlaceholderKey="notifications.mail.search"
        can={can}
        openOnClick
        renderRecord={(id, close) => <MailPanel key={id} id={id} onClose={close} />}
        renderCell={{
          deliveryState: (r) => t(`notifications.mail.status.${String(r.deliveryState)}`),
          mailTo: (r) => <span dir="ltr">{String(r.mailTo ?? "")}</span>,
          mailKind: (r) => <span dir="ltr">{String(r.mailKind ?? "")}</span>,
          sentAt: (r) => <DateTimeText value={r.sentAt as string} />,
        }}
      />
    </div>
  );
}

function MailPanel({ id, onClose }: { id: string; onClose: () => void }) {
  const { t, formatDateTime } = useI18n();
  /** A value of the message shown in a read-only field. */
  const shown = (name: string, value: string): FieldBinding<string> => ({ name, value, onChange: () => undefined, errors: [], readOnly: true });
  const [mail, setMail] = useState<Mail | null>(null);
  const form = useRecordForm<Mail, Record<string, never>>(
    { load: (signal) => api<Mail>("GET", `/api/notifications/mail/${id}`, undefined, { signal }), initial: () => ({}), canEdit: false, save: (_d, m) => Promise.resolve(m as Mail) },
    id,
  );
  useEffect(() => setMail(form.record), [form.record]);
  return (
    <RecordForm form={form} record={{ type: "notifications.mails", id }} label={t("notifications.mail.form")} title={mail?.subject ?? ""} readOnlyReason={t("notifications.mail.readOnly")} onClose={onClose}>
      {mail && (
        <FormSection title={t("notifications.mail.message")}>
          {/* The message as it was sent, in read-only fields: the address, what became of it, when, and its text as written. */}
          <TextField field={shown("toAddress", mail.toAddress)} label={t("notifications.mail.to")} dir="ltr" />
          <TextField field={shown("status", t(`notifications.mail.status.${mail.status}`))} label={t("notifications.mail.status")} />
          <TextField field={shown("sentAt", mail.sentAt ? formatDateTime(mail.sentAt) : "")} label={t("notifications.mail.sentAt")} />
          <div className="nt-mail-body field wide" lang={mail.language}>
            <textarea readOnly className="nt-mail-text" dir={mail.language === "ar" ? "rtl" : "ltr"} rows={Math.min(16, Math.max(4, mail.body.split("\n").length + 1))} value={mail.body} aria-label={t("notifications.mail.message")} />
          </div>
        </FormSection>
      )}
    </RecordForm>
  );
}
