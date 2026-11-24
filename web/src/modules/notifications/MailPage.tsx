import { useEffect, useState } from "react";
import { api } from "../../kernel/api";
import { FormSection, RecordForm } from "../../kernel/forms/RecordForm";
import { useRecordForm } from "../../kernel/forms/useRecordForm";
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
  const { t } = useI18n();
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
          <dl className="jb-facts">
            <dt>{t("notifications.mail.to")}</dt>
            <dd dir="ltr">{mail.toAddress}</dd>
            <dt>{t("notifications.mail.status")}</dt>
            <dd>{t(`notifications.mail.status.${mail.status}`)}</dd>
            <dt>{t("notifications.mail.sentAt")}</dt>
            <dd>
              <DateTimeText value={mail.sentAt} />
            </dd>
          </dl>
          <div className="nt-mail-body" dir={mail.language === "ar" ? "rtl" : "ltr"} lang={mail.language}>
            {mail.body}
          </div>
        </FormSection>
      )}
    </RecordForm>
  );
}
