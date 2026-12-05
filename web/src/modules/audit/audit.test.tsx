import { act } from "react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { RecordForm } from "../../kernel/forms/RecordForm";
import { useRecordForm } from "../../kernel/forms/useRecordForm";
import { formatValue } from "../../kernel/lists/format";
import type { ListColumn } from "../../kernel/lists/model";
import { I18nProvider } from "../../kernel/i18n";
import { SessionProvider } from "../../kernel/session";
import { ShortcutProvider } from "../../kernel/shortcuts";
import { mockFetch, render, settle, setInput, type Rendered } from "../../test/render";
import { extensions } from "./extensions";
import { fieldName, valueText, type AuditHistory, type ValueFormat } from "./model";

let view: Rendered | undefined;

beforeEach(() => {
  localStorage.clear();
  window.history.replaceState(null, "", "/identity/users/u7");
});

afterEach(() => {
  view?.unmount();
  view = undefined;
});

const session = (permissions: string[]) => ({
  authenticated: true,
  user: { id: "u1", email: "admin@alnoor.example", displayName: "Mariam Al Mansoori", language: "en" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م" },
  permissions,
  menu: [],
  expiresAt: null,
});

const role = "0192a7c0-0000-7000-8000-000000000001";
const first: AuditHistory = {
  recordType: "identity.users",
  items: [
    {
      id: "e3", occurredAt: "2026-10-24T10:15:00Z", actorId: "u9", actorName: "Noor Editor", actorNameAr: "نور المحرر", actorKind: "user", action: "update",
      changes: [
        { field: "email", old: "shamma@mail.example", new: "shamma.new@mail.example" },
        { field: "is_active", old: true, new: false },
      ],
    },
    {
      id: "e2", occurredAt: "2026-10-23T08:00:00Z", actorId: "u1", actorName: "Mariam Al Mansoori", actorNameAr: null, actorKind: "user", action: "update",
      changes: [{ field: "password_hash", old: "[redacted]", new: "[redacted]" }, { field: "role_ids", old: [], new: [role] }],
    },
  ],
  next: "e2",
  names: { [role]: { name: "Sales clerk", nameAr: "موظف مبيعات" } },
};
const older: AuditHistory = {
  recordType: "identity.users",
  items: [{ id: "e1", occurredAt: "2026-10-01T06:00:00Z", actorId: null, actorName: "Demo data", actorNameAr: "بيانات تجريبية", actorKind: "seed", action: "insert",
    changes: [{ field: "id", new: "u7" }, { field: "email", new: "shamma@mail.example" }, { field: "custom_fields.region", new: "North" }] }],
  next: null,
  names: {},
};

function serve(permissions: string[]) {
  return mockFetch((_method, url) => {
    if (url === "/api/auth/session") return { status: 200, body: session(permissions) };
    const parsed = new URL(url, "http://localhost");
    if (parsed.pathname === "/api/audit/records/u7" && parsed.searchParams.get("type") === "identity.users") {
      if (parsed.searchParams.get("take") === "20" && window.location.hash === "#file-newest") {
        // A file attached to the record was removed after the record's own last change: the history lists it (as another kind's row).
        const file = { id: "f9", occurredAt: "2026-10-25T09:00:00Z", actorId: "u1", actorName: "Mariam Al Mansoori", actorNameAr: "مريم المنصوري", actorKind: "user", action: "delete",
          changes: [{ field: "name", old: "Visa copy.pdf" }, { field: "record_id", old: "u7" }], table: "attachments.files" };
        return { status: 200, body: { ...first, items: [file, ...first.items.map((e) => ({ ...e, table: "identity.users" }))] } };
      }
      if (parsed.searchParams.get("take") === "20" && window.location.hash === "#one-save") {
        // One save wrote two rows (the record's own fields, then its custom fields).
        const [a] = first.items;
        const same = { ...a!, id: "e3b", occurredAt: "2026-10-24T10:15:00.400Z", changes: [{ field: "custom_fields.region", old: "North", new: "South" }] };
        return { status: 200, body: { ...first, items: [same, a!, first.items[1]!], next: null, fields: { "custom_fields.region": { labelEn: "Region", labelAr: "المنطقة", type: "text", decimals: 0 } } } };
      }
      return { status: 200, body: parsed.searchParams.get("before") === "e2" ? older : first };
    }
    return { status: 404, body: {} };
  });
}

type Thing = { id: string; name: string; version: number };

function Form({ id }: { id: string | null }) {
  const form = useRecordForm<Thing, { name: string }>({
    load: async () => ({ id: id ?? "", name: "Shamma Al Romaithi", version: 1 }),
    initial: (r) => ({ name: r?.name ?? "" }),
    save: async (d) => ({ id: id ?? "", name: d.name, version: 2 }),
    canEdit: true,
  }, id);
  return (
    <RecordForm form={form} record={{ type: "identity.users", id }} title="Shamma Al Romaithi">
      <p>body</p>
    </RecordForm>
  );
}

async function show(language: "en" | "ar", id: string | null = "u7") {
  view = await render(
    <I18nProvider initial={language}>
      <SessionProvider>
        <ShortcutProvider>
          <Form id={id} />
        </ShortcutProvider>
      </SessionProvider>
    </I18nProvider>,
  );
  await settle();
  await settle();
  return view;
}

const press = (code: string, key: string) =>
  act(() => {
    window.dispatchEvent(new KeyboardEvent("keydown", { code, key, altKey: true, bubbles: true }));
  });

describe("a record's history on its form", () => {
  it("shows the latest change under the heading: who, when, and each field's old and new value", async () => {
    const calls = serve(["identity.users.read", "audit.log.read"]);
    const { container } = await show("en");
    const latest = container.querySelector('[data-testid="audit-latest"]')!;
    expect(latest.textContent).toContain("Changed by Noor Editor");
    expect(latest.textContent).toContain("E-mail: from shamma@mail.example to shamma.new@mail.example");
    expect(latest.textContent).toContain("Active: from Yes to No");
    expect(latest.querySelector("time")!.getAttribute("datetime")).toBe("2026-10-24T10:15:00Z");
    expect(calls.some((c) => c.url === "/api/audit/records/u7?type=identity.users&take=20")).toBe(true);
    // The whole history is read only when asked for.
    expect(calls.filter((c) => c.url.startsWith("/api/audit/records/") && !c.url.includes("take=20"))).toEqual([]);
  });

  it("tells the record's own latest change under the heading, not a file of it removed later as if the record were deleted", async () => {
    window.location.hash = "#file-newest";
    try {
      serve(["identity.users.read", "audit.log.read"]);
      const { container } = await show("en");
      const latest = container.querySelector('[data-testid="audit-latest"]')!;
      expect(latest.textContent).toContain("Changed by Noor Editor");
      expect(latest.textContent).not.toContain("Deleted by");
      expect(latest.textContent).not.toContain("Mariam");
      view?.unmount();
      serve(["identity.users.read", "audit.log.read"]);
      const arabic = await show("ar");
      expect(arabic.container.querySelector('[data-testid="audit-latest"]')!.textContent).not.toContain("مريم");
    } finally {
      window.location.hash = "";
    }
  });

  it("shows what one save changed in one line: the record's own fields and its custom fields together", async () => {
    window.location.hash = "#one-save";
    serve(["identity.users.read", "audit.log.read"]);
    const { container } = await show("en");
    const latest = container.querySelector('[data-testid="audit-latest"]')!;
    expect(latest.textContent).toContain("Region: from North to South");
    expect(latest.textContent).toContain("E-mail: from shamma@mail.example to shamma.new@mail.example");
    // A change another person made earlier is not part of it.
    expect(latest.textContent).not.toContain("Sales clerk");
    window.location.hash = "";
  });

  it("opens the whole history with Alt+Y: every change, every field, names for ids, secrets hidden, older changes on demand, Escape closes", async () => {
    const calls = serve(["identity.users.read", "audit.log.read"]);
    const { container } = await show("en");
    expect(container.querySelector('[data-testid="audit-history"]')).toBeNull();
    press("KeyY", "y");
    await settle();
    const panel = container.querySelector('[data-testid="audit-history"]')!;
    expect(panel).not.toBeNull();
    expect(document.activeElement?.tagName).toBe("H3");
    const events = [...panel.querySelectorAll(".audit-event")];
    expect(events.map((e) => e.querySelector("strong")!.textContent)).toEqual(["Changed by Noor Editor", "Changed by Mariam Al Mansoori"]);
    const rows = (event: Element) => [...event.querySelectorAll("tbody tr")].map((r) => [...r.children].map((c) => c.textContent));
    expect(rows(events[0]!)).toEqual([["E-mail", "shamma@mail.example", "shamma.new@mail.example"], ["Active", "Yes", "No"]]);
    expect(rows(events[1]!)).toEqual([["Password", "(hidden)", "(hidden)"], ["role_ids", "(empty)", "Sales clerk"]]);
    expect(panel.querySelector('a[href="/audit/log?filter=recordId+eq+%27u7%27"]')).not.toBeNull();

    // Find one field's changes.
    setInput(panel.querySelector<HTMLInputElement>('input[type="search"]')!, "mail");
    await settle();
    expect([...panel.querySelectorAll(".audit-event")].length).toBe(1);
    expect(rows(panel.querySelector(".audit-event")!)).toEqual([["E-mail", "shamma@mail.example", "shamma.new@mail.example"]]);
    setInput(panel.querySelector<HTMLInputElement>('input[type="search"]')!, "");
    await settle();

    // Older changes, a page at a time; a creation lists its first values (the record's own id is not a field).
    const more = [...panel.querySelectorAll("button")].find((b) => b.textContent === "Show older changes")!;
    await act(async () => more.click());
    await settle();
    expect(calls.some((c) => c.url === "/api/audit/records/u7?type=identity.users&before=e2")).toBe(true);
    const created = [...panel.querySelectorAll(".audit-event")].at(-1)!;
    expect(created.querySelector("strong")!.textContent).toBe("Created by Demo data");
    expect(rows(created)).toEqual([["E-mail", "shamma@mail.example"], ["custom_fields.region", "North"]]);
    expect([...panel.querySelectorAll("button")].some((b) => b.textContent === "Show older changes")).toBe(false);

    await act(async () => {
      panel.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
    });
    expect(container.querySelector('[data-testid="audit-history"]')).toBeNull();
  });

  it("reads in Arabic: field names, the person's Arabic name, the change line", async () => {
    serve(["identity.users.read", "audit.log.read"]);
    const { container } = await show("ar");
    const latest = container.querySelector('[data-testid="audit-latest"]')!;
    expect(latest.textContent).toContain("عدّله نور المحرر");
    expect(latest.textContent).toContain("البريد الإلكتروني: من shamma@mail.example إلى shamma.new@mail.example");
    press("KeyY", "y");
    await settle();
    expect(container.querySelector('[data-testid="audit-history"] h3')!.textContent).toBe("السجل");
  });

  it("is offered only to a user whose roles let them read the audit trail", async () => {
    const calls = serve(["identity.users.read"]);
    const { container } = await show("en");
    expect(container.querySelector('[data-record-panel="audit.history"]')).toBeNull();
    expect(container.querySelector('[data-testid="audit-latest"]')).toBeNull();
    press("KeyY", "y");
    await settle();
    expect(container.querySelector('[data-testid="audit-history"]')).toBeNull();
    expect(calls.filter((c) => c.url.startsWith("/api/audit/"))).toEqual([]);
  });

  it("is not offered for a record being created", async () => {
    const calls = serve(["identity.users.read", "audit.log.read"]);
    const { container } = await show("en", null);
    expect(container.querySelector('[data-record-panel="audit.history"]')).toBeNull();
    expect(container.querySelector('[data-testid="audit-latest"]')).toBeNull();
    expect(calls.filter((c) => c.url.startsWith("/api/audit/"))).toEqual([]);
  });

  it("is a record panel every record form offers, with its key", () => {
    const item = extensions.record!.find((r) => r.key === "audit.history")!;
    expect(item.chord).toBe("Alt+KeyY");
    expect(item.summary).toBeTypeOf("function");
  });
});

describe("recorded values", () => {
  const t = (key: string, params?: Record<string, string | number>) => {
    const texts: Record<string, string> = { "audit.value.empty": "(empty)", "audit.value.hidden": "(hidden)", "audit.value.yes": "Yes", "audit.value.no": "No", "audit.field.email": "E-mail" };
    return (texts[key] ?? key) + (params ? JSON.stringify(params) : "");
  };
  const f: ValueFormat = { t, formatDateTime: (v) => `time(${v})`, formatNumber: (n) => `n${n}`, language: "en", names: { [role]: { name: "Sales clerk", nameAr: "موظف مبيعات" } } };
  it("reads as people read them", () => {
    expect(valueText(null, f)).toBe("(empty)");
    expect(valueText("", f)).toBe("(empty)");
    expect(valueText("[redacted]", f)).toBe("(hidden)");
    expect(valueText(true, f)).toBe("Yes");
    expect(valueText(3, f)).toBe("n3");
    expect(valueText(2026, f, undefined, "period_year")).toBe("2026");
    expect(valueText(2026, f, undefined, "quantity")).toBe("n2026");
    expect(valueText("2026-10-24T10:15:00+04:00", f)).toBe("time(2026-10-24T10:15:00+04:00)");
    expect(valueText([role, "x"], f)).toBe("Sales clerk, x");
    expect(valueText(role, { ...f, language: "ar" })).toBe("موظف مبيعات");
    expect(valueText({ a: 1 }, f)).toBe('{"a":1}');
    expect(fieldName("email", t)).toBe("E-mail");
    expect(fieldName("custom_fields.region", t)).toBe("custom_fields.region");
  });

  it("a choice shows the chosen option's label, never its code, only for the kind and field that name it", () => {
    const texts: Record<string, string> = { "audit.choice.numbering.sequences.reset.yearly": "Every year", "audit.choice.numbering.sequences.reset.monthly": "Every month" };
    const g: ValueFormat = { ...f, t: (key) => texts[key] ?? key, recordType: "numbering.sequences" };
    expect(valueText("yearly", g, undefined, "reset")).toBe("Every year");
    expect(valueText("monthly", g, undefined, "reset")).toBe("Every month");
    expect(valueText("yearly", g, undefined, "prefix")).toBe("yearly");
    expect(valueText("yearly", { ...g, recordType: "contacts.contacts" }, undefined, "reset")).toBe("yearly");
    expect(valueText("yearly", g)).toBe("yearly");
  });

  it("a sequence's stored 'starts again' codes (0, 1, 2) and its kinds of document read as the labels of the audit strings, in both languages", async () => {
    const en = (await import("./i18n/en.json")).default as Record<string, string>;
    const ar = (await import("./i18n/ar.json")).default as Record<string, string>;
    for (const [texts, language, expected] of [[en, "en", ["Never", "Every year", "Every month"]], [ar, "ar", ["أبدًا", "كل سنة", "كل شهر"]]] as const) {
      const g: ValueFormat = { ...f, language, t: (key) => texts[key] ?? key, recordType: "numbering.sequences" };
      expect([0, 1, 2].map((code) => valueText(code, g, undefined, "reset"))).toEqual(expected);
      expect(valueText("sales.order", g, undefined, "document_type")).not.toBe("sales.order");
      expect(fieldName("reset", (key) => texts[key] ?? key)).toBe(language === "en" ? "Starts again" : "يبدأ من جديد");
    }
  });

  it("a list cell holding several of its column's values shows their labels; ids of other records are counted", () => {
    const column = { key: "fields", labelKey: "x", type: "choice", sortable: false, filterable: true, groupable: false, aggregate: false, hidden: false, operators: [],
      choices: [{ value: "email", labelKey: "audit.field.email" }, { value: "phone", labelKey: "audit.field.phone" }] } as ListColumn;
    const format = { t: (k: string) => (k === "audit.field.email" ? "E-mail" : k === "audit.field.phone" ? "Phone" : k), formatDateTime: String, formatDate: String, formatNumber: String, formatDecimal: String };
    expect(formatValue(column, ["email", "phone"], format)).toBe("E-mail, Phone");
    expect(formatValue(column, ["0192a7c0-0000-7000-8000-000000000001"], format)).toBe("1");
  });
});
