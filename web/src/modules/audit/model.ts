import { api } from "../../kernel/api";

/** One field of a change, as stored: its name and its value before and after (text, number, flag,
 * list or nothing). A creation has only new values, a deletion only old ones. */
export type FieldChange = { field: string; old?: unknown; new?: unknown };

/** One change of a record (GET /api/audit/records/{id}?type=…). */
export type AuditEvent = {
  id: string;
  occurredAt: string;
  actorId: string | null;
  actorName: string;
  actorNameAr: string | null;
  actorKind: string;
  action: "insert" | "update" | "delete";
  changes: FieldChange[];
  /** The kind of record the change is of (`schema.table`): the asked record's own, or one that belongs to it (a file attached to it). */
  table?: string | null;
  /** Set on an entry of a record that belongs to the shown one (a file of the record): the string key of what it is called,
   * and the fields of it that only link it to the record. */
  childLabelKey?: string;
  hiddenFields?: string[];
};

/** A record's name in English and, when it has one, in Arabic. */
export type RecordName = { name: string; nameAr: string | null };

/** A custom field as the trail names it (the tenant's own words, in both languages) and, for a number, its decimals. */
export type FieldLabel = { labelEn: string; labelAr: string; type: string; decimals: number; options?: { value: string; labelEn: string; labelAr: string }[] };

export type AuditHistory = { recordType: string | null; items: AuditEvent[]; next: string | null; names: Record<string, RecordName>; fields?: Record<string, FieldLabel> };

/** One page of a record's history, newest first; `before` continues after the last change shown. */
export function readHistory(type: string, id: string, options: { take?: number; before?: string | null; signal?: AbortSignal } = {}): Promise<AuditHistory> {
  const query = new URLSearchParams({ type });
  if (options.take) query.set("take", String(options.take));
  if (options.before) query.set("before", options.before);
  return api<AuditHistory>("GET", `/api/audit/records/${encodeURIComponent(id)}?${query}`, undefined, { signal: options.signal });
}

/** The address of the audit log narrowed to one record's changes. */
export function logAddress(id: string): string {
  return `/audit/log?${new URLSearchParams({ filter: `recordId eq '${id}'` })}`;
}

/** The address of the audit log narrowed to one person's changes. */
export function personAddress(actorId: string): string {
  return `/audit/log?${new URLSearchParams({ filter: `actorId eq '${actorId}'` })}`;
}

/** The value the trigger writes in place of a secret. */
export const redacted = "[redacted]";

const isoInstant = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:\d{2})$/;
const isoDate = /^\d{4}-\d{2}-\d{2}$/;
const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export type ValueFormat = {
  t: (key: string, params?: Record<string, string | number>) => string;
  formatDateTime: (value: string) => string;
  formatNumber: (value: number) => string;
  /** A calendar date (yyyy-mm-dd) in the user's date format (dd/mm/yyyy). */
  formatDate?: (value: string) => string;
  /** A decimal string at the given scale (never through a binary float). */
  formatDecimal?: (value: string, scale?: number) => string;
  language: string;
  names?: Record<string, RecordName>;
  /** The custom fields the changes mention, by stored name (custom_fields.key). */
  fields?: Record<string, FieldLabel>;
  /** The kind of record the values belong to (schema.table): a choice's option is named by audit.choice.<kind>.<field>.<value>. */
  recordType?: string | null;
};

/** A stored value as the screen shows it: a flag as Yes or No, a list joined, nothing as
 * "(empty)", a secret as "(hidden)", a time in the user's format, a record's id by its name. */
export function valueText(value: unknown, f: ValueFormat, decimals?: number, field?: string): string {
  // A choice shows the chosen option's label (the module registers it as audit.choice.<kind>.<field>.<value>),
  // never its code.
  // A tenant's single-select custom field shows the option's label in the screen's language, never the stored key.
  if (field && typeof value === "string" && value !== "") {
    const custom = f.fields?.[field];
    const option = custom?.type === "select" ? custom.options?.find((o) => o.value === value) : undefined;
    if (option) return (f.language === "ar" ? option.labelAr || option.labelEn : option.labelEn || option.labelAr) || value;
  }
  if (field && f.recordType && (typeof value === "string" || typeof value === "number") && value !== "") {
    const key = `audit.choice.${f.recordType}.${field}.${value}`;
    const text = f.t(key);
    if (text !== key) return text;
    // A country is shown by its name in the screen's language, a kind of record by its name.
    if (typeof value === "string" && /^country$|_country$/.test(field) && /^[A-Z]{2}$/.test(value)) {
      try {
        const name = new Intl.DisplayNames([f.language], { type: "region" }).of(value);
        if (name && name !== value) return name;
      } catch {
        /* keep the code */
      }
    }
    if (typeof value === "string" && /(^|_)(record_type|lookup_target)$/.test(field)) {
      const kind = f.t(`audit.kind.${value}`);
      if (kind !== `audit.kind.${value}`) return kind;
    }
  }
  if (value === null || value === undefined || value === "") return f.t("audit.value.empty");
  if (value === true) return f.t("audit.value.yes");
  if (value === false) return f.t("audit.value.no");
  // A calendar year is a plain year, never grouped ("2026", not "2,026").
  if (typeof value === "number" && field && /(^|_)year$/.test(field) && Number.isInteger(value) && value >= 1000 && value <= 9999) return String(value);
  if (typeof value === "number") {
    // A number keeps its fraction: the decimals a custom field was declared with, else those it has
    // (25000.5 is not 25,001).
    if (Number.isInteger(value) && decimals === undefined) return f.formatNumber(value);
    const text = String(value);
    return f.formatDecimal && /^-?\d+(\.\d+)?$/.test(text) ? f.formatDecimal(text, decimals) : f.formatNumber(value);
  }
  if (Array.isArray(value)) return value.length === 0 ? f.t("audit.value.empty") : value.map((v) => valueText(v, f, decimals)).join(", ");
  if (typeof value === "string") {
    if (value === redacted) return f.t("audit.value.hidden");
    if (isoInstant.test(value)) return f.formatDateTime(value);
    if (isoDate.test(value) && f.formatDate) return f.formatDate(value);
    const name = uuid.test(value) ? f.names?.[value.toLowerCase()] ?? f.names?.[value] : undefined;
    if (name) return f.language === "ar" && name.nameAr ? name.nameAr : name.name;
    return value;
  }
  return JSON.stringify(value);
}

/** A field's name in the screen's language; a custom field or one without a name shows as stored. */
export function fieldName(field: string, t: (key: string) => string): string {
  const key = `audit.field.${field}`;
  const text = t(key);
  return text === key ? field : text;
}

/** A field's name for the person reading in `language`: a custom field by the tenant's own label in
 * that language, any other by the product's name for it. */
export function fieldLabel(field: string, f: Pick<ValueFormat, "t" | "language" | "fields">): string {
  const custom = f.fields?.[field];
  if (custom) return (f.language === "ar" ? custom.labelAr || custom.labelEn : custom.labelEn || custom.labelAr) || field;
  return fieldName(field, f.t);
}

/** The decimals of a custom number field a change mentions, or undefined. */
export function fieldDecimals(field: string, f: Pick<ValueFormat, "fields">): number | undefined {
  const custom = f.fields?.[field];
  return custom?.type === "number" ? custom.decimals : undefined;
}

/** The person who made a change, in the screen's language. */
export function actorText(event: Pick<AuditEvent, "actorName" | "actorNameAr">, language: string): string {
  return language === "ar" && event.actorNameAr ? event.actorNameAr : event.actorName;
}

/** The fields a change shows (the record's own id is the record, not one of its fields). */
export function shownChanges(event: AuditEvent): FieldChange[] {
  return event.changes.filter((c) => c.field !== "id" && !event.hiddenFields?.includes(c.field));
}

/** A calendar date (yyyy-mm-dd) as the user's date format shows it, read as that local day (never shifted by a time zone). */
export function calendarDate(format: { date: (value: Date) => string }): (value: string) => string {
  return (value) => {
    const [y, m, d] = value.split("-").map(Number);
    return format.date(new Date(y!, m! - 1, d!));
  };
}
