import { useEffect, useMemo, useRef, useState } from "react";
import { api } from "../../kernel/api";
import { SelectField, TextField } from "../../kernel/forms/fields";
import { FormSection, RecordForm, type RecordNavigation } from "../../kernel/forms/RecordForm";
import { newRecord, useRecordPanel } from "../../kernel/forms/recordPanel";
import { useRecordForm, type FormErrors } from "../../kernel/forms/useRecordForm";
import { useI18n } from "../../kernel/i18n";
import { ListView } from "../../kernel/lists/ListView";
import { useSession } from "../../kernel/session";
import { useShortcut } from "../../kernel/shortcuts";
import { DateTime, StateBadge } from "./parts";
import type { CreatedToken, GrantablePermission, Token, TokenState } from "./types";

/**
 * API tokens: the list of the workspace's tokens with the open one beside it. Alt+N makes one: a name, how many
 * days it works and the permissions it holds (never more than the maker's own). The secret is shown once, above
 * the list, with a copy button; it cannot be read again. An open token can be revoked at once.
 */
export function TokensPage() {
  const { t } = useI18n();
  const { can } = useSession();
  const panel = useRecordPanel(can("integrations.tokens.create"));
  const [secret, setSecret] = useState<CreatedToken | null>(null);
  const latest = useRef({ startNew: panel.startNew });
  latest.current = { startNew: panel.startNew };
  useShortcut({
    id: "integrations.tokens.new",
    chord: "Alt+KeyN",
    labelKey: "integrations.token.new",
    keywordsKey: "integrations.action.newTokenKeywords",
    groupKey: "integrations.shortcut.group",
    enabled: Boolean(panel.startNew),
    run: () => latest.current.startNew?.(),
  });
  return (
    <div className="ig-list">
      {secret && <SecretNotice created={secret} onDone={() => setSecret(null)} />}
      <ListView
        listKey="integrations.tokens"
        titleKey="integrations.tokens.title"
        countKey="integrations.tokens.count"
        searchPlaceholderKey="integrations.tokens.search"
        can={can}
        openOnClick
        reloadKey={panel.reload}
        openId={panel.openId}
        onOpenIdChange={panel.onOpenIdChange}
        renderRecord={(id, close, nav) => (
          <TokenForm key={panel.formKey} id={id === newRecord ? null : id} nav={nav} onSaved={panel.saved} onClose={close} onCreated={setSecret} />
        )}
        actions={
          panel.startNew && (
            <button type="button" className="button primary" onClick={panel.startNew} title={t("integrations.token.newHint")} aria-keyshortcuts="Alt+N">
              {t("integrations.token.new")}
            </button>
          )
        }
        renderCell={{
          tokenHint: (r) => <span dir="ltr" className="num">…{String(r.tokenHint ?? "")}</span>,
          tokenName: (r) => (
            <span>
              {String(r.tokenName ?? "")} <StateBadge state={r.state as TokenState} />
            </span>
          ),
        }}
      />
    </div>
  );
}

/** The new token's secret, once: copied with one key press, then gone. */
function SecretNotice({ created, onDone }: { created: CreatedToken; onDone: () => void }) {
  const { t } = useI18n();
  const [copied, setCopied] = useState(false);
  const ref = useRef<HTMLButtonElement>(null);
  useEffect(() => ref.current?.focus(), []);
  async function copy() {
    try {
      await navigator.clipboard.writeText(created.secret);
      setCopied(true);
    } catch {
      setCopied(false);
    }
  }
  return (
    <div className="ig-secret" role="alert">
      <p>{t("integrations.token.secretOnce", { name: created.tokenName })}</p>
      <code dir="ltr" className="ig-secret-value" data-testid="token-secret">
        {created.secret}
      </code>
      <p className="ig-hint">{t("integrations.token.bearerHint")}</p>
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

type Draft = { tokenName: string; days: string; permissions: string[] };

function TokenForm({ id, nav, onSaved, onClose, onCreated }: { id: string | null; nav?: RecordNavigation; onSaved: (id: string) => void; onClose: () => void; onCreated: (created: CreatedToken) => void }) {
  const { t } = useI18n();
  const { can } = useSession();
  const [grantable, setGrantable] = useState<GrantablePermission[]>([]);
  const [problem, setProblem] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const form = useRecordForm<Token, Draft>(
    {
      load: id === null ? undefined : (signal) => api<Token>("GET", `/api/integrations/tokens/${id}`, undefined, { signal }),
      initial: (token) => ({ tokenName: token?.tokenName ?? "", days: "90", permissions: token?.permissions ?? [] }),
      // A token never changes once made: only a new one is edited.
      canEdit: id === null && can("integrations.tokens.create"),
      validate: (draft): FormErrors => (draft.permissions.length === 0 ? { permissions: [t("integrations.token.permissionsNeeded")] } : {}),
      save: async (draft) => {
        const created = await api<CreatedToken>("POST", "/api/integrations/tokens", {
          tokenName: draft.tokenName.trim() || null,
          permissions: draft.permissions,
          expiresInDays: Number(draft.days),
        });
        onCreated(created);
        return created;
      },
      onSaved: (saved) => onSaved(saved.id),
    },
    id,
  );
  useEffect(() => {
    if (id !== null || !can("integrations.tokens.create")) return;
    const controller = new AbortController();
    api<GrantablePermission[]>("GET", "/api/integrations/tokens/permissions", undefined, { signal: controller.signal }).then(setGrantable, () => undefined);
    return () => controller.abort();
  }, [id, can]);
  const token = form.record;
  const dayChoices = ["7", "30", "90", "180", "365"].map((d) => ({ value: d, label: t("integrations.token.days", { count: Number(d) }) }));

  async function revoke() {
    if (!token) return;
    setBusy(true);
    setProblem(null);
    try {
      const revoked = await api<Token>("POST", `/api/integrations/tokens/${token.id}/revoke`);
      form.adopt(revoked);
      onSaved(revoked.id);
    } catch (error) {
      setProblem(error instanceof Error ? error.message : String(error));
    } finally {
      setBusy(false);
    }
  }

  return (
    <RecordForm
      form={form}
      record={{ type: "integrations.api_tokens", id }}
      label={t("integrations.token.form")}
      title={token ? token.tokenName : t("integrations.token.new")}
      subtitle={token ? <StateBadge state={token.state} /> : undefined}
      saveLabel={token ? undefined : t("integrations.token.make")}
      readOnlyReason={token ? t("integrations.token.readOnly") : undefined}
      onClose={onClose}
      nav={nav}
      actions={
        token?.canRevoke && (
          <button type="button" className="button danger" disabled={busy} onClick={() => void revoke()} title={t("integrations.token.revokeHint")}>
            {t("integrations.token.revoke")}
          </button>
        )
      }
    >
      {problem && (
        <div className="alert" role="alert">
          {problem}
        </div>
      )}
      <FormSection title={t("integrations.token.general")}>
        <TextField field={form.bind("tokenName")} label={t("integrations.token.name")} maxLength={120} autoFocus={id === null} hint={t("integrations.token.nameHint")} />
        {token ? (
          <dl className="ig-facts">
            <dt>{t("integrations.token.hint")}</dt>
            <dd dir="ltr" className="num" translate="no">…{token.tokenHint}</dd>
            <dt>{t("integrations.token.madeBy")}</dt>
            <dd>{token.userName ?? "—"}</dd>
            <dt>{t("integrations.token.expiresAt")}</dt>
            <dd><DateTime value={token.expiresAt} /></dd>
            {token.revokedAt && (
              <>
                <dt>{t("integrations.token.revokedAt")}</dt>
                <dd><DateTime value={token.revokedAt} /></dd>
              </>
            )}
          </dl>
        ) : (
          <SelectField field={form.bind("days") as never} label={t("integrations.token.expiresIn")} options={dayChoices} />
        )}
      </FormSection>
      <FormSection title={t("integrations.token.permissions")}>
        {token ? (
          <ul className="ig-permissions" aria-label={t("integrations.token.permissions")}>
            {token.permissions.map((p) => (
              <li key={p} dir="ltr" translate="no">
                {p}
              </li>
            ))}
          </ul>
        ) : (
          <PermissionChoice grantable={grantable} selected={form.draft.permissions} onChange={form.set("permissions")} errors={form.errors.permissions ?? []} />
        )}
      </FormSection>
    </RecordForm>
  );
}

/** The permissions to give a token, by module, with a filter and a select-all per module. */
function PermissionChoice({ grantable, selected, onChange, errors }: { grantable: GrantablePermission[]; selected: string[]; onChange: (next: string[]) => void; errors: string[] }) {
  const { t } = useI18n();
  const [filter, setFilter] = useState("");
  const chosen = useMemo(() => new Set(selected), [selected]);
  const groups = useMemo(() => {
    const word = filter.trim().toLowerCase();
    const map = new Map<string, { label: string; items: GrantablePermission[] }>();
    for (const p of grantable) {
      if (word && !p.label.toLowerCase().includes(word) && !p.key.toLowerCase().includes(word)) continue;
      const group = map.get(p.module) ?? { label: p.moduleLabel, items: [] };
      group.items.push(p);
      map.set(p.module, group);
    }
    return [...map.entries()];
  }, [grantable, filter]);
  const toggle = (keys: string[], on: boolean) => {
    const next = new Set(chosen);
    for (const k of keys) {
      if (on) next.add(k);
      else next.delete(k);
    }
    onChange([...next].sort());
  };
  return (
    <div className="ig-choice" data-field="permissions">
      <input type="search" className="ig-filter" value={filter} onChange={(event) => setFilter(event.target.value)} placeholder={t("integrations.token.filterPermissions")} aria-label={t("integrations.token.filterPermissions")} />
      {errors.map((e) => (
        <p key={e} className="field-error" role="alert">
          {e}
        </p>
      ))}
      {groups.length === 0 && <p className="ig-hint">{t("integrations.token.noPermissions")}</p>}
      {groups.map(([module, group]) => {
        const keys = group.items.map((p) => p.key);
        const all = keys.every((k) => chosen.has(k));
        return (
          <fieldset key={module} className="ig-group">
            <legend>
              <label>
                <input type="checkbox" checked={all} onChange={() => toggle(keys, !all)} aria-label={t("integrations.token.allOf", { module: group.label })} /> {group.label}
              </label>
            </legend>
            {group.items.map((p) => (
              <label key={p.key} className="ig-check" title={p.key}>
                <input type="checkbox" checked={chosen.has(p.key)} onChange={() => toggle([p.key], !chosen.has(p.key))} /> {p.label}
              </label>
            ))}
          </fieldset>
        );
      })}
    </div>
  );
}
