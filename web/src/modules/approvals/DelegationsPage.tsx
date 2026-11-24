import { useEffect, useRef, useState } from "react";
import { api } from "../../kernel/api";
import { BooleanField, DateField, SelectField, TextField } from "../../kernel/forms/fields";
import { FormSection, RecordForm, type RecordNavigation } from "../../kernel/forms/RecordForm";
import { newRecord, useRecordPanel } from "../../kernel/forms/recordPanel";
import { useRecordForm } from "../../kernel/forms/useRecordForm";
import { useI18n } from "../../kernel/i18n";
import { ListView } from "../../kernel/lists/ListView";
import { useSession } from "../../kernel/session";
import { useShortcut } from "../../kernel/shortcuts";
import { useLocalized } from "./RequestsPage";
import type { Approver, DelegationRow } from "./types";

type Draft = { toEmail: string; startsOn: string; endsOn: string; isEnabled: boolean; note: string };

const today = () => new Date().toISOString().slice(0, 10);

/**
 * Stand-ins: whom the caller handed their approvals to while away, and from whom they stand in. The person who stands in sees the
 * waiting requests in their inbox and may decide them; the request's history says on whose behalf. Alt+N hands approvals over.
 */
export function DelegationsPage() {
  const { t } = useI18n();
  const { can } = useSession();
  const panel = useRecordPanel(can("approvals.delegations.manage"));
  const latest = useRef({ startNew: panel.startNew });
  latest.current = { startNew: panel.startNew };
  useShortcut({ id: "approvals.delegations.new", chord: "Alt+KeyN", labelKey: "approvals.delegation.new", keywordsKey: "approvals.delegation.newKeywords", groupKey: "approvals.shortcut.group", enabled: Boolean(panel.startNew), run: () => latest.current.startNew?.() });
  return (
    <div className="ap-list">
      <ListView
        listKey="approvals.delegations"
        titleKey="approvals.delegations.title"
        countKey="approvals.delegations.count"
        searchPlaceholderKey="approvals.delegations.search"
        can={can}
        openOnClick
        reloadKey={panel.reload}
        openId={panel.openId}
        onOpenIdChange={panel.onOpenIdChange}
        renderRecord={(id, close, nav) => <DelegationForm key={panel.formKey || id} id={id === newRecord ? null : id} nav={nav} onSaved={panel.saved} onClose={close} />}
        actions={
          panel.startNew && (
            <button type="button" className="button primary" onClick={panel.startNew} title={t("approvals.delegation.newHint")} aria-keyshortcuts="Alt+N">
              {t("approvals.delegation.new")}
            </button>
          )
        }
        renderCell={{ startsOn: (r) => <DateText value={r.startsOn as string} />, endsOn: (r) => <DateText value={r.endsOn as string} /> }}
      />
    </div>
  );
}

function DateText({ value }: { value: string }) {
  const { format } = useI18n();
  return <span>{value ? format.date(value) : ""}</span>;
}

function DelegationForm({ id, nav, onSaved, onClose }: { id: string | null; nav?: RecordNavigation; onSaved: (id: string) => void; onClose: () => void }) {
  const { t } = useI18n();
  const { can } = useSession();
  const localized = useLocalized();
  const [colleagues, setColleagues] = useState<Approver[]>([]);
  const [search, setSearch] = useState("");
  useEffect(() => {
    if (!can("approvals.delegations.manage")) return;
    const controller = new AbortController();
    api<Approver[]>("GET", `/api/approvals/delegations/colleagues?search=${encodeURIComponent(search)}`, undefined, { signal: controller.signal }).then(setColleagues, () => undefined);
    return () => controller.abort();
  }, [search, can]);
  const form = useRecordForm<DelegationRow, Draft>(
    {
      load: id === null ? undefined : (signal) => api<DelegationRow>("GET", `/api/approvals/delegations/${id}`, undefined, { signal }),
      initial: (r) => ({ toEmail: r?.toUserEmail ?? "", startsOn: r?.startsOn ?? today(), endsOn: r?.endsOn ?? today(), isEnabled: r?.isEnabled ?? true, note: r?.delegationNote ?? "" }),
      canEdit: id === null ? can("approvals.delegations.manage") : can("approvals.delegations.manage"),
      save: (d, row) => {
        const body = { toEmail: d.toEmail || null, startsOn: d.startsOn || null, endsOn: d.endsOn || null, isEnabled: d.isEnabled, note: d.note.trim() || null };
        return row === null ? api<DelegationRow>("POST", "/api/approvals/delegations", body) : api<DelegationRow>("PUT", `/api/approvals/delegations/${row.id}`, { ...body, version: row.version });
      },
      onSaved: (saved) => onSaved(saved.id),
    },
    id,
  );
  const row = form.record;
  const given = row === null || row.canUpdate;
  const options = colleagues.map((c) => ({ value: c.email ?? "", label: `${localized(c.nameEn, c.nameAr)}${c.email ? ` (${c.email})` : ""}` }));
  if (row && !options.some((o) => o.value === row.toUserEmail)) options.unshift({ value: row.toUserEmail, label: row.toUserName });
  return (
    <RecordForm
      form={form}
      record={{ type: "approvals.delegations", id }}
      label={t("approvals.delegation.form")}
      title={row ? `${row.fromUserName} → ${row.toUserName}` : t("approvals.delegation.new")}
      readOnlyReason={row && !row.canUpdate ? t("approvals.delegation.receivedOnly") : undefined}
      onClose={onClose}
      nav={nav}
    >
      <FormSection title={t("approvals.delegation.general")}>
        <SelectField field={form.bind("toEmail")} label={t("approvals.delegation.to")} options={options} empty={t("approvals.delegation.chooseColleague")} searchable disabled={!given} autoFocus={id === null} />
        <input type="search" value={search} onChange={(e) => setSearch(e.target.value)} aria-label={t("approvals.delegation.findColleague")} placeholder={t("approvals.delegation.findColleague")} hidden={!given} />
        <DateField field={form.bind("startsOn")} label={t("approvals.delegation.startsOn")} />
        <DateField field={form.bind("endsOn")} label={t("approvals.delegation.endsOn")} />
        <BooleanField field={form.bind("isEnabled")} label={t("approvals.delegation.enabled")} />
        <TextField field={form.bind("note")} label={t("approvals.delegation.note")} maxLength={500} />
        {row && <p className="muted">{row.isActive ? t("approvals.delegation.activeNow") : t("approvals.delegation.notActiveNow")}</p>}
      </FormSection>
    </RecordForm>
  );
}
