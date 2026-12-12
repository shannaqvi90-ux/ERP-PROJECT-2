import { existsSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { act } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { extensions, type ModuleAction } from "../../kernel/extensions";
import { translate } from "../../kernel/i18n";
import { matchRoute, recordInAddress, routes } from "../../kernel/router";
import { ShortcutProvider, useCommand } from "../../kernel/shortcuts";
import type { PaletteItem } from "../../kernel/extensions";
import { type Call, readerMayWrite, settleUntilQuiet } from "../../test/keySweep";
import { listDefinitions } from "../../test/lists";
import { mockFetch, render, settle, setInput, type Rendered } from "../../test/render";
import { App } from "./App";
import { PendingCommand } from "./AppShell";
import { offeredActions, offeredRecordActions } from "./paletteActions";

// G2 in the command palette (critic p04 round 7: the palette could open screens and records but
// start no module action; the fix lets modules contribute actions and lists the screen's own
// commands, and this file holds the line that comes with it: an action a user may not run is never
// offered). Module actions are offered only with their permission and their screen's; started from
// anywhere, each opens its screen and runs that screen's own command. A user who may only read
// runs every entry the palette offers on every screen, accepting whatever each opens, and no write
// leaves. scripts/palette-plant-self-test.mjs plants faults that this file must catch.

let view: Rendered | undefined;
let calls: Call[] = [];

beforeEach(() => {
  localStorage.clear();
  window.print = () => undefined;
});
afterEach(() => {
  view?.unmount();
  view = undefined;
  vi.useRealTimers();
});

const en = (key: string) => translate("en", key);

/** Every permission the identity, tenancy and contacts screens and actions know. */
const every = [
  "approvals.rules.read",
  "approvals.rules.create",
  "approvals.rules.update",
  "approvals.delegations.read",
  "approvals.delegations.manage",
  "approvals.demo.read",
  "approvals.demo.create",
  "approvals.demo.update",
  "notifications.preferences.read",
  "notifications.preferences.update",
  "contacts.contacts.read",
  "contacts.contacts.create",
  "contacts.contacts.update",
  "contacts.contacts.archive",
  "identity.profile.update",
  "identity.users.read",
  "identity.users.create",
  "identity.users.update",
  "identity.users.delete",
  "identity.users.resetPassword",
  "identity.roles.read",
  "identity.roles.create",
  "identity.roles.update",
  "identity.roles.delete",
  "identity.signIns.read",
  "tenancy.companies.read",
  "tenancy.companies.create",
  "tenancy.companies.update",
  "tenancy.branches.read",
  "tenancy.branches.create",
  "tenancy.branches.update",
  "tenancy.access.read",
  "tenancy.tenant.read",
  "tenancy.workplace.read",
  "tenancy.workplace.switch",
  "reports.catalog.read",
  "numbering.sequences.read",
  "numbering.sequences.update",
  "currency.currencies.read",
  "currency.currencies.update",
  "currency.rates.read",
  "currency.rates.create",
  "currency.rates.update",
  "currency.rates.delete",
  "currency.rates.import",
  "jobs.jobs.read",
  "jobs.jobs.run",
  "jobs.jobs.cancel",
  "jobs.jobs.output",
  "jobs.schedules.read",
  "jobs.schedules.create",
  "jobs.schedules.update",
  "customfields.fields.read",
  "customfields.fields.manage",
  "importexport.exports.read",
  "importexport.exports.create",
  "importexport.exports.download",
  "integrations.tokens.read",
  "integrations.tokens.create",
  "integrations.tokens.revoke",
  "integrations.webhooks.read",
  "integrations.webhooks.create",
  "integrations.webhooks.update",
  "integrations.webhooks.delete",
  "integrations.deliveries.read",
  "integrations.deliveries.replay",
];

/** A user who may read every screen and change nothing but their own settings. */
const reader = ["identity.profile.update", "identity.users.read", "identity.roles.read", "identity.signIns.read", "tenancy.companies.read", "tenancy.branches.read", "tenancy.workplace.read",
  "currency.currencies.read", "currency.rates.read", "contacts.contacts.read", "numbering.sequences.read", "jobs.jobs.read", "jobs.schedules.read", "customfields.fields.read", "importexport.exports.read"];

const session = (permissions: string[], language = "en") => ({
  authenticated: true,
  user: { id: "me", email: "mariam@alnoor.example", displayName: "Mariam Al Mansoori", language, numerals: "latn" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م" },
  permissions,
  menu: routes
    .filter((r) => r.path !== "/" && (!r.permission || permissions.includes(r.permission)))
    .map((r) => ({ key: r.path.slice(1).replace("/", "."), labelKey: r.titleKey, path: r.path, group: "settings" })),
  expiresAt: null,
});

const column = (key: string) => ({ key, labelKey: "tenancy.company.code", type: "text", sortable: true, filterable: true, groupable: false, aggregate: false, hidden: false, choices: [], operators: ["eq", "contains"] });
const definitions: Record<string, unknown> = {
  "identity.users": { ...listDefinitions["identity.users"], printable: true },
  "identity.roles": { ...listDefinitions["identity.roles"], printable: true },
  "tenancy.companies": { key: "tenancy.companies", labelKey: "tenancy.companies.title", endpoint: "/api/tenancy/companies", columns: [column("code")], searchFields: ["code"], defaultSort: "code", presets: [], canShare: false, maxTake: 200, printable: true },
  "tenancy.branches": { key: "tenancy.branches", labelKey: "tenancy.branches.title", endpoint: "/api/tenancy/branches", columns: [column("code")], searchFields: ["code"], defaultSort: "code", presets: [], canShare: false, maxTake: 200, printable: true },
  "customfields.fields": { key: "customfields.fields", labelKey: "customfields.fields.title", endpoint: "/api/customfields/fields", columns: [column("labelEn")], searchFields: ["labelEn"], defaultSort: "recordType", presets: [], canShare: false, maxTake: 200, printable: true },
  "numbering.sequences": { key: "numbering.sequences", labelKey: "numbering.sequences.title", endpoint: "/api/numbering/sequences", columns: [column("nameEn")], searchFields: ["nameEn"], defaultSort: "nameEn", presets: [], canShare: false, maxTake: 200, printable: true },
  "currency.currencies": { key: "currency.currencies", labelKey: "currency.currencies.title", endpoint: "/api/currency/currencies", columns: [column("code")], searchFields: ["code"], defaultSort: "code", presets: [], canShare: false, maxTake: 200, printable: true },
  "jobs.jobs": { key: "jobs.jobs", labelKey: "jobs.jobs.title", endpoint: "/api/jobs/jobs", columns: [column("titleEn")], searchFields: ["titleEn"], defaultSort: "-createdAt", presets: [], canShare: false, maxTake: 200, printable: true },
  "jobs.schedules": { key: "jobs.schedules", labelKey: "jobs.schedules.title", endpoint: "/api/jobs/schedules", columns: [column("scheduleName")], searchFields: ["scheduleName"], defaultSort: "scheduleName", presets: [], canShare: false, maxTake: 200, printable: true },
  "approvals.rules": { key: "approvals.rules", labelKey: "approvals.rules.title", endpoint: "/api/approvals/rules", columns: [column("ruleName")], searchFields: ["ruleName"], defaultSort: "ruleName", presets: [], canShare: false, maxTake: 200, printable: true },
  "approvals.delegations": { key: "approvals.delegations", labelKey: "approvals.delegations.title", endpoint: "/api/approvals/delegations", columns: [column("delegationNote")], searchFields: ["delegationNote"], defaultSort: "-startsOn", presets: [], canShare: false, maxTake: 200, printable: true },
  "approvals.demo": { key: "approvals.demo", labelKey: "approvals.demo.title", endpoint: "/api/approvals/demo", columns: [column("demoTitle")], searchFields: ["demoTitle"], defaultSort: "-createdAt", presets: [], canShare: false, maxTake: 200, printable: true },
  "currency.rates": { key: "currency.rates", labelKey: "currency.rates.title", endpoint: "/api/currency/rates", columns: [column("currencyCode")], searchFields: ["currencyCode"], defaultSort: "currencyCode", presets: [], canShare: false, maxTake: 200, printable: true },
  "integrations.tokens": { key: "integrations.tokens", labelKey: "integrations.tokens.title", endpoint: "/api/integrations/tokens", columns: [column("tokenName")], searchFields: ["tokenName"], defaultSort: "-createdAt", presets: [], canShare: false, maxTake: 200, printable: true },
  "integrations.webhooks": { key: "integrations.webhooks", labelKey: "integrations.webhooks.title", endpoint: "/api/integrations/webhooks", columns: [column("webhookName")], searchFields: ["webhookName"], defaultSort: "webhookName", presets: [], canShare: false, maxTake: 200, printable: true },
  "integrations.deliveries": { key: "integrations.deliveries", labelKey: "integrations.deliveries.title", endpoint: "/api/integrations/deliveries", columns: [column("eventType")], searchFields: ["eventType"], defaultSort: "-createdAt", presets: [], canShare: false, maxTake: 200, printable: true },
  "contacts.contacts": { key: "contacts.contacts", labelKey: "contacts.contacts.title", endpoint: "/api/contacts/contacts", columns: [column("nameEn")], searchFields: ["nameEn"], defaultSort: "nameEn", presets: [], canShare: false, maxTake: 200, printable: true },
};

const contactId = "0190a000-0000-7000-8000-0000000000c1";
const contact = {
  id: contactId, kind: "organisation", code: "C-DEMO-1", nameEn: "Falcon Building Materials LLC", nameAr: "فالكون لمواد البناء ذ.م.م", organisationId: null,
  organisationName: null, organisationNameAr: null, jobTitle: null, email: "accounts@falcon.example", phone: "+971 4 555 0100", mobile: null, website: null,
  addressLine1: null, addressLine2: null, area: null, city: "Dubai", emirate: "dubai", poBox: null, country: "AE", addressAr: null, tags: [],
  tradeLicenceNumber: null, taxRegistrationNumber: null, defaultCurrency: "AED", creditLimit: null, notes: null, isActive: true, peopleCount: 0,
  createdAt: "2026-10-03T00:00:00Z", updatedAt: "2026-10-03T00:00:00Z", version: 2,
};
const sequenceRow = { id: "seq1", companyId: "c9", companyCode: "AN-AJM", documentType: "purchasing.order", nameEn: "Purchase order", nameAr: "أمر شراء", prefix: "PO-{YYYY}-", suffix: "", padding: 5, reset: "yearly", gapless: false, perBranch: false, nextNumber: "PO-2026-00148", nextValue: 148, workingCompany: true, updatedAt: "2026-10-01T00:00:00Z", version: 1, canUpdate: true };
const jobRow = { id: "job1", jobType: "jobs.selfCheck", titleEn: "Self-check of the job queue", titleAr: "فحص ذاتي لطابور المهام", jobStatus: "succeeded", startedBy: "user", progressPercent: 100, progressEn: "", progressAr: "", runAt: "2026-10-29T08:00:00Z", startedAt: "2026-10-29T08:00:01Z", finishedAt: "2026-10-29T08:00:03Z", tryCount: 1, maxAttempts: 1, errorCode: null, errorEn: "", errorAr: "", createdAt: "2026-10-29T08:00:00Z", updatedAt: "2026-10-29T08:00:03Z", version: 1, canRerun: false, canCancel: false };
const scheduleRow = { id: "sch1", scheduleName: "Clean up", jobType: "jobs.cleanup", typeNameEn: "Clean up finished jobs", typeNameAr: "تنظيف المهام المنتهية", cronTiming: "30 3 * * *", isEnabled: true, nextRunAt: "2026-10-30T23:30:00Z", lastRunAt: null, lastJobId: null, updatedAt: "2026-10-29T08:00:00Z", version: 1, canUpdate: false };
const currencyRow = { id: "cur1", code: "EUR", nameEn: "Euro", nameAr: "يورو", minorUnits: 2, isActive: true, maxRateAgeDays: 7, quoteCurrency: "AED", latestRate: "4.2875", latestRateDate: "2026-10-23", latestRateReference: null, version: 1, everyCompany: true };
const rateRow = { id: "rate1", rateDate: "2026-10-23", currencyCode: "EUR", exchangeRate: "4.2875", quoteCurrency: "AED", inverseRate: "0.23323615", source: "manual", reference: null, updatedAt: "2026-10-23T08:00:00Z", version: 1 };
const clerk = { id: "r-clerk", nameEn: "Contacts clerk", nameAr: "كاتب جهات الاتصال", permissions: ["identity.users.read"], isSystem: false, userCount: 1, version: 1 };
const user = {
  id: "u1", email: "clerk@alnoor.example", displayName: "Salem Clerk", language: "en", isActive: true, roleIds: ["r-clerk"],
  lastSignInAt: "2026-10-03T08:00:00Z", createdAt: "2026-10-01T00:00:00Z", version: 4, pendingSetup: false, companyRoles: [],
};
const signIns = {
  items: [{ id: "s1", occurredAt: "2026-10-03T08:00:00Z", outcome: "succeeded", ipAddress: "10.0.0.1", userAgent: "Firefox", sessionActive: true }],
  total: 1,
  paused: [{ source: "10.0.0.9", until: "2026-10-03T09:00:00Z", failures: 5 }],
};
const company = {
  id: "c9", code: "AN-AJM", legalNameEn: "Al Noor Ajman LLC", legalNameAr: "النور عجمان ذ.م.م", tradeLicenceNumber: null, tradeLicenceAuthority: null,
  taxRegistrationNumber: null, baseCurrency: "AED", fiscalYearStartMonth: 1, fiscalYearStartDay: 1, addressLine1: null, addressLine2: null, city: null,
  emirate: "ajman", poBox: null, country: "AE", addressAr: null, phone: null, email: null, website: null, hasLogo: false, logoHash: null, isActive: true,
  branchCount: 1, createdAt: "2026-10-03T00:00:00Z", updatedAt: "2026-10-03T00:00:00Z", version: 1, everyBranch: true,
  // As the server answers every company row: whether the user works in every company of the workspace.
  everyCompany: true,
};
const branch = {
  id: "b1", companyId: "c9", companyCode: "AN-AJM", code: "AJM-HQ", nameEn: "Ajman head office", nameAr: "المكتب الرئيسي عجمان", addressLine1: null, addressLine2: null,
  city: null, emirate: "ajman", poBox: null, country: "AE", addressAr: null, phone: null, email: null, isActive: true, version: 3,
};
const workplace = {
  companyId: "c9", branchId: "b1",
  companies: [{ id: "c9", code: "AN-AJM", legalNameEn: "Al Noor Ajman LLC", legalNameAr: "النور عجمان ذ.م.م", baseCurrency: "AED", branches: [{ id: "b1", code: "AJM-HQ", nameEn: "Ajman head office", nameAr: "المكتب الرئيسي عجمان" }] }],
};

/** The app at `path` for a user with `permissions`; writes are answered as a server would answer
 * them when allowed (the gate judges what is sent, not what the server would refuse). */
async function open(
  path: string,
  permissions: string[],
  options: { language?: "en" | "ar"; companies?: (typeof company)[]; neverSignedIn?: boolean; slowLists?: boolean; bare?: boolean } = {},
) {
  view?.unmount();
  window.history.replaceState(null, "", path);
  const companies = options.companies ?? [company];
  // bare: the user holds no role and the role grants nothing, so no record is beyond anyone.
  const base = options.bare ? { ...user, roleIds: [] } : user;
  const shown = options.neverSignedIn ? { ...base, lastSignInAt: null } : base;
  const role = options.bare ? { ...clerk, permissions: [] } : clerk;
  calls = mockFetch((method, url, body) => {
    const p = new URL(url, "http://localhost").pathname;
    if (url === "/api/auth/session") return { status: 200, body: session(permissions, options.language) };
    const list = /^\/api\/lists\/([^/]+)\/(definition|views)$/.exec(p);
    if (list) {
      const reply = list[2] === "views" ? { status: 200, body: { items: [] } } : { status: 200, body: definitions[list[1]!] };
      // A list that loads after its screen has offered its commands (a busy server).
      return options.slowLists ? new Promise<typeof reply>((r) => setTimeout(() => r(reply), 120)) : reply;
    }
    // Archive and restore answer the contact, as the server does.
    if (method === "POST" && /^\/api\/contacts\/contacts\/[^/]+\/(archive|restore)$/.test(p)) return { status: 200, body: { ...contact, isActive: p.endsWith("/restore"), version: contact.version + 1 } };
    if (method !== "GET") return { status: 200, body: { ...(body as object), id: "x1", version: 1, sessionsEnded: 0 } };
    if (p === "/api/identity/users") return { status: 200, body: { items: [shown], total: 1, next: null } };
    if (p === "/api/identity/users/u1") return { status: 200, body: shown };
    if (p === "/api/identity/users/u1/sign-ins") return { status: 200, body: signIns };
    if (p === "/api/identity/users/u1/passkeys") return { status: 200, body: [] };
    if (p === "/api/identity/users/u1/access") return { status: 200, body: { userId: "u1", roles: [], permissions: [] } };
    if (p === "/api/identity/roles") return { status: 200, body: { items: [role], total: 1, next: null } };
    if (p === "/api/identity/roles/r-clerk") return { status: 200, body: role };
    if (p === "/api/identity/permissions") return { status: 200, body: [] };
    if (p === "/api/identity/companies") return { status: 200, body: [] };
    if (p === "/api/tenancy/companies") return { status: 200, body: { items: companies, total: companies.length, next: null } };
    if (p === "/api/tenancy/companies/c9") return { status: 200, body: companies[0] };
    if (p === "/api/tenancy/branches") return { status: 200, body: { items: [branch], total: 1, next: null } };
    if (p === "/api/tenancy/branches/b1") return { status: 200, body: branch };
    if (p === "/api/tenancy/workplace") return { status: 200, body: workplace };
    if (p === "/api/contacts/contacts") return { status: 200, body: { items: [contact], total: 1, next: null } };
    if (p === "/api/contacts/contacts/defaults") return { status: 200, body: { country: "AE", defaultCurrency: "AED", baseCurrency: "AED" } };
    if (p === "/api/contacts/contacts/duplicates") return { status: 200, body: [] };
    if (p === `/api/contacts/contacts/${contactId}`) return { status: 200, body: contact };
    if (p === "/api/customfields/fields") return { status: 200, body: { items: [], total: 0, next: null } };
    if (p === "/api/customfields/record-types") return { status: 200, body: [{ table: "contacts.contacts", labelKey: "contacts.menu.contacts", canBePointedAt: true, fieldCount: 0 }] };
    if (p === "/api/numbering/sequences") return { status: 200, body: { items: [sequenceRow], total: 1, next: null } };
    if (p === "/api/numbering/sequences/seq1") return { status: 200, body: { ...sequenceRow, companyNameEn: "Al Noor Ajman LLC", companyNameAr: "النور عجمان ذ.م.م", previewBranchId: null, today: "2026-10-25", branches: [], counters: [], recent: [], createdAt: "2026-10-01T00:00:00Z" } };
    if (p === "/api/approvals/rules") return { status: 200, body: { items: [], total: 0, next: null } };
    if (p === "/api/approvals/delegations") return { status: 200, body: { items: [], total: 0, next: null } };
    if (p === "/api/approvals/demo") return { status: 200, body: { items: [], total: 0, next: null } };
    if (p === "/api/approvals/record-types") return { status: 200, body: [{ key: "approvals.demo_requests", nameEn: "Purchase request (demo)", nameAr: "طلب شراء (تجريبي)", hasAmount: true, canSubmit: true }] };
    if (p === "/api/notifications/preferences") return { status: 200, body: [] };
    if (p === "/api/jobs/types") return { status: 200, body: [{ key: "jobs.selfCheck", nameEn: "Self-check of the job queue", nameAr: "فحص ذاتي لطابور المهام", descriptionEn: null, descriptionAr: null, maxAttempts: 1, timeoutSeconds: 120, startable: true, schedulable: true }] };
    if (p === "/api/jobs/jobs") return { status: 200, body: { items: [jobRow], total: 1, next: null } };
    if (p === "/api/jobs/jobs/job1") return { status: 200, body: { ...jobRow, type: "jobs.selfCheck", status: "succeeded", source: "user", progress: 100, attempts: 1, typeNameEn: "Self-check of the job queue", typeNameAr: "فحص ذاتي لطابور المهام", priority: 0, cancelRequested: false, payload: {}, result: null, hasOutput: false, outputName: null, outputContentType: null, outputBytes: 0, scheduleId: null, rerunOf: null, attemptLog: [], canDownload: false } };
    if (p === "/api/jobs/schedules") return { status: 200, body: { items: [scheduleRow], total: 1, next: null } };
    if (p === "/api/jobs/schedules/sch1") return { status: 200, body: { ...scheduleRow, name: "Clean up", type: "jobs.cleanup", cron: "30 3 * * *", payload: {}, timeZone: "Asia/Dubai", createdAt: "2026-10-01T00:00:00Z" } };
    if (p === "/api/currency/currencies") return { status: 200, body: { items: [currencyRow], total: 1, next: null } };
    if (p === "/api/currency/currencies/cur1") return { status: 200, body: { ...currencyRow, number: 978, isBaseCurrency: false, createdAt: "2026-10-01T00:00:00Z", updatedAt: "2026-10-01T00:00:00Z", everyCompany: true, isoPublished: "2026-09-17" } };
    if (p === "/api/currency/rates") return { status: 200, body: { items: [rateRow], total: 1, next: null } };
    if (p === "/api/currency/rates/rate1") return { status: 200, body: { id: "rate1", rateDate: "2026-10-23", currency: "EUR", rate: "4.2875", quoteCurrency: "AED", inverseRate: "0.23323615", source: "manual", reference: null, createdAt: "2026-10-23T08:00:00Z", updatedAt: "2026-10-23T08:00:00Z", version: 1, everyCompany: true } };
    if (p === "/api/integrations/tokens") return { status: 200, body: { items: [{ id: "t1", tokenName: "Warehouse sync", tokenHint: "a1B2", state: "active", expiresAt: "2026-12-30T08:00:00Z", revokedAt: null, permissionCount: 1, createdAt: "2026-10-01T08:00:00Z", version: 1, canRevoke: true }], total: 1, next: null } };
    if (p === "/api/integrations/tokens/permissions") return { status: 200, body: [] };
    if (p === "/api/integrations/webhooks") return { status: 200, body: { items: [{ id: "w1", webhookName: "Warehouse system", webhookUrl: "https://hooks.example.com/erp", eventCount: 1, isActive: true, createdAt: "2026-10-01T08:00:00Z", version: 1, canUpdate: true }], total: 1, next: null } };
    if (p === "/api/integrations/webhooks/events") return { status: 200, body: [] };
    if (p === "/api/integrations/deliveries") return { status: 200, body: { items: [], total: 0, next: null } };
    return { status: 404, body: {} };
  });
  view = await render(<App language={options.language ?? "en"} />);
  await settleUntilQuiet(() => calls, () => document.querySelector("main") !== null);
}

function press(init: KeyboardEventInit & { code: string }, target: EventTarget = document.activeElement ?? document.body) {
  act(() => {
    target.dispatchEvent(new KeyboardEvent("keydown", { bubbles: true, cancelable: true, ...init }));
  });
}

const palette = () => document.querySelector<HTMLElement>('[role="dialog"].palette');

async function openPalette(query = ""): Promise<HTMLInputElement> {
  press({ code: "KeyK", key: "k", ctrlKey: true });
  await settle();
  const input = palette()!.querySelector<HTMLInputElement>('input[role="combobox"]')!;
  if (query) setInput(input, query);
  // Availability checks and record sources answer (after the palette's short debounce).
  await act(async () => {
    await new Promise((r) => setTimeout(r, 150));
  });
  await settleUntilQuiet(() => calls);
  return input;
}

type Offered = { group: string; title: string; option: HTMLElement };
const offered = (): Offered[] =>
  [...document.querySelectorAll<HTMLElement>('.palette [role="group"]')].flatMap((group) =>
    [...group.querySelectorAll<HTMLElement>('[role="option"]')].map((option) => ({
      group: group.getAttribute("aria-label") ?? "",
      title: option.querySelector(".palette-option-title")?.textContent ?? "",
      option,
    })),
  );

const done = () => !document.querySelector(".app[data-pending-action]");

/** Chooses the list's first row from the keyboard, as asked by an action that needs a record:
 * the grid takes the focus, Enter opens its first row. */
async function chooseFirstRow() {
  await settleUntilQuiet(() => calls, () => document.querySelector('main [role="grid"] [role="row"][aria-rowindex="2"]') !== null);
  const grid = document.querySelector<HTMLElement>('main [role="grid"]')!;
  expect(grid, "the list's grid").not.toBeNull();
  act(() => grid.focus());
  press({ code: "Enter", key: "Enter" }, grid);
  await settleUntilQuiet(() => calls);
}

/** A minimum from gauntlet/ratchet.json: gates may only grow (CLAUDE.md rule 9). */
function ratchetMinimum(key: string): number {
  const file = process.env.ERP_RATCHET ?? resolve(import.meta.dirname, "../../../../gauntlet/ratchet.json");
  expect(existsSync(file), `ratchet file ${file}`).toBe(true);
  const value = (JSON.parse(readFileSync(file, "utf8")) as { minimums: Record<string, number> }).minimums[key];
  expect(value, `ratchet minimum ${key}`).toBeTypeOf("number");
  return value!;
}

describe("module actions in the command palette", () => {
  it("every action is declared whole: a permission, one of its module's screens, its name and words in English and Arabic", () => {
    const actions = extensions.actions;
    expect(actions.length).toBeGreaterThanOrEqual(ratchetMinimum("g2.paletteActionsChecked"));
    for (const action of actions) {
      expect(action.permission, action.key).toMatch(/^[a-z]+\.[a-zA-Z]+\.[a-zA-Z]+$/);
      const route = matchRoute(action.path);
      expect(route?.path, `${action.key}: ${action.path} is a screen`).toBe(action.path);
      expect(route?.permission, `${action.key}: its screen names a permission`).toBeTruthy();
      for (const key of [action.labelKey, action.keywordsKey].filter((k): k is string => Boolean(k))) {
        expect(translate("en", key), `${action.key}: ${key} in English`).not.toBe(key);
        expect(translate("ar", key), `${action.key}: ${key} in Arabic`).not.toBe(key);
        expect(translate("ar", key), `${action.key}: ${key} translated`).not.toBe(translate("en", key));
      }
    }
  });

  it("offers an action only with its permission and its screen's: the filter, for every action", () => {
    for (const action of extensions.actions) {
      const screen = matchRoute(action.path)!.permission!;
      const without = (missing: string) => (p: string) => every.includes(p) && p !== missing;
      expect(offeredActions([action], (p) => every.includes(p)).map((a) => a.key), action.key).toEqual([action.key]);
      expect(offeredActions([action], without(action.permission)), `${action.key} without ${action.permission}`).toEqual([]);
      expect(offeredActions([action], without(screen)), `${action.key} without ${screen}`).toEqual([]);
      // Each further permission the action's record commands need (critic p04 round 9, plant P4:
      // with the filter's check of requires removed, every test still passed).
      for (const further of action.requires ?? []) {
        expect(offeredActions([action], without(further)), `${action.key} without ${further}`).toEqual([]);
      }
    }
    // The filter is judged on actions that name further permissions.
    expect(extensions.actions.filter((a) => (a.requires?.length ?? 0) > 0).length).toBeGreaterThanOrEqual(ratchetMinimum("g2.paletteActionsWithRequires"));
  });

  it("Allow sign-in again is not offered to a user who may change users but not see the sign-in history, in English or Arabic (critic p04 round 9, plant P4)", async () => {
    const unblock = extensions.actions.find((a) => a.key === "identity.users.unblock")!;
    expect(unblock.requires).toContain("identity.signIns.read");
    const changer = ["identity.profile.update", "identity.users.read", "identity.users.update"];
    expect(offeredActions(extensions.actions, (p) => changer.includes(p)).map((a) => a.key)).toEqual(["identity.users.print"]);
    expect(offeredActions(extensions.actions, (p) => [...changer, "identity.signIns.read"].includes(p)).map((a) => a.key).sort()).toEqual(
      ["identity.users.history", "identity.users.print", "identity.users.unblock"],
    );
    for (const language of ["en", "ar"] as const) {
      const title = translate(language, unblock.labelKey);
      await open("/", changer, { language });
      await openPalette(title);
      expect(offered().filter((o) => o.title === title).map((o) => o.title), language).toEqual([]);
      // The control: the same user with the sign-in history is offered it.
      await open("/", [...changer, "identity.signIns.read"], { language });
      await openPalette(title);
      expect(offered().filter((o) => o.title === title).length, `${language} with identity.signIns.read`).toBe(1);
    }
  });

  for (const action of extensions.actions) {
    it(`${action.key}: shown in the palette only to a user whose roles grant ${action.permission} and its screen`, async () => {
      const title = en(action.labelKey);
      const screen = matchRoute(action.path)!.permission!;
      for (const [permissions, expected] of [
        [every, true],
        [every.filter((p) => p !== action.permission), false],
        [every.filter((p) => p !== screen), false],
      ] as const) {
        await open("/", permissions);
        await openPalette(title);
        const found = offered().filter((o) => o.title === title);
        expect(found.length, `${action.key} for ${permissions.length} permissions`).toBe(expected ? 1 : 0);
      }
    });
  }

  // Actions that act on a new record or the whole list; those that ask for a record first (pick)
  // are judged below, each with the record chosen.
  for (const action of extensions.actions.filter((a) => !a.pick)) {
    it(`${action.key}: started from home, it opens ${action.path} and runs the screen's own command there`, async () => {
      await open("/", every);
      await openPalette(en(action.labelKey));
      const entry = offered().find((o) => o.title === en(action.labelKey));
      expect(entry, "offered").toBeDefined();
      act(() => entry!.option.click());
      await settleUntilQuiet(() => calls, done);
      expect(done(), "the screen offered the command and it ran").toBe(true);
      expect(window.location.pathname.startsWith(action.path)).toBe(true);
      expect(document.querySelector(".status-notice")).toBeNull();
      if (action.command === "lists.print") expect(document.querySelector('[role="menu"]'), "the print or export menu is open").not.toBeNull();
      else expect(recordInAddress(), "a new record is open").toBe("new");
    });
  }

  it("every action that asks for a record says what to choose, in English and Arabic, and runs no command before", async () => {
    const picks = extensions.actions.filter((a) => a.pick);
    expect(picks.map((a) => a.key)).toEqual(expect.arrayContaining(["identity.roles.copy", "identity.users.history", "identity.users.unblock"]));
    for (const action of picks) {
      for (const language of ["en", "ar"] as const) {
        expect(translate(language, action.pick!), `${action.key} ${language}`).not.toBe(action.pick);
      }
      await open("/", every);
      await openPalette(en(action.labelKey));
      const before = calls.length;
      act(() => offered().find((o) => o.title === en(action.labelKey))!.option.click());
      await settleUntilQuiet(() => calls);
      expect(window.location.pathname, action.key).toBe(action.path);
      expect(document.querySelector("[data-pick-prompt]")?.textContent, action.key).toBe(en(action.pick!));
      expect(done(), `${action.key} waits for a record`).toBe(false);
      expect(calls.slice(before).filter((c) => c.method !== "GET"), action.key).toEqual([]);
      expect(recordInAddress(), action.key).toBeNull();
    }
  });

  // Critic p03 round 10 (plant U1): without its requires, Allow sign-in again was offered to a user
  // who may change users but not see the sign-in history, and opened a tab they do not have; no
  // test noticed. An action that asks for a record runs a command of that record (and maybe a
  // second one), which the record offers only under its own conditions: for each permission of the
  // action's module, a user holding everything but it is either not offered the action, or the
  // action runs to its end for them (the record chosen offers every command it runs). The record is
  // one no permission check of its own refuses (a user holding no role, a role granting nothing).
  it("an action that asks for a record runs to its end for every user it is offered to: its requires name what the record's commands need", async () => {
    const problems: string[] = [];
    let runs = 0;
    for (const action of extensions.actions.filter((a) => a.pick)) {
      const module = action.permission.split(".")[0]!;
      const screen = matchRoute(action.path)!.permission!;
      for (const missing of every.filter((p) => p.startsWith(`${module}.`) && p !== action.permission && p !== screen)) {
        const permissions = every.filter((p) => p !== missing);
        // Not offered by the filter: nothing to run.
        if (offeredActions([action], (p) => permissions.includes(p)).length === 0) continue;
        await open("/", permissions, { bare: true });
        await openPalette(en(action.labelKey));
        const entry = offered().find((o) => o.title === en(action.labelKey) && o.group === en("shell.palette.group.actions"));
        if (!entry) continue;
        act(() => entry.option.click());
        await settleUntilQuiet(() => calls, done);
        if (document.querySelector("[data-pick-prompt]")) {
          await chooseFirstRow();
          await settleUntilQuiet(() => calls, done);
        }
        runs++;
        if (!done()) problems.push(`${action.key} without ${missing}: offered, but the record chosen does not offer ${[action.command, action.then].filter(Boolean).join(" then ")}`);
      }
    }
    expect(problems).toEqual([]);
    console.log(`record actions run without one permission of their module: ${runs}`);
    expect(runs).toBeGreaterThanOrEqual(ratchetMinimum("g2.paletteRequiresRuns"));
  }, 60_000);

  it("Copy a role from home: the roles list asks for the role, and the role chosen opens its copy", async () => {
    await open("/", every);
    await openPalette("copy role");
    expect(offered()[0]?.title).toBe(en("identity.action.copyRole"));
    press({ code: "Enter", key: "Enter" });
    await settleUntilQuiet(() => calls);
    expect(window.location.pathname).toBe("/identity/roles");
    await chooseFirstRow();
    expect(done(), "the copy ran").toBe(true);
    expect(document.querySelector("main")!.textContent).toContain(en("identity.roles.copyTitle").split("{")[0]!.trim());
    expect(document.querySelector("[data-pick-prompt]")).toBeNull();
  });

  it("Show the sign-in history from home, in Arabic: the user chosen opens on the history tab", async () => {
    await open("/", every, { language: "ar" });
    await openPalette("سجل تسجيل الدخول");
    expect(offered()[0]?.title).toBe(translate("ar", "identity.action.history"));
    press({ code: "Enter", key: "Enter" });
    await settleUntilQuiet(() => calls);
    expect(document.querySelector("[data-pick-prompt]")?.textContent).toBe(translate("ar", "identity.action.historyPick"));
    await chooseFirstRow();
    expect(done()).toBe(true);
    expect(document.querySelector('[role="tab"][aria-selected="true"]')?.textContent).toBe(translate("ar", "identity.tab.history"));
  });

  it("Allow a user to sign in again from home: the history opens and the user chosen is allowed again", async () => {
    await open("/", every);
    await openPalette("unblock");
    expect(offered()[0]?.title).toBe(en("identity.action.unblock"));
    press({ code: "Enter", key: "Enter" });
    await settleUntilQuiet(() => calls);
    const before = calls.length;
    await chooseFirstRow();
    await settleUntilQuiet(() => calls, done);
    expect(done()).toBe(true);
    expect(calls.slice(before).some((c) => c.method === "POST" && /^\/api\/identity\/users\/[^/]+\/unblock$/.test(c.url))).toBe(true);
    expect(document.querySelector(".status-notice")).toBeNull();
  });

  it("an action that asks for a record is dropped, without a word, when the user leaves its screen", async () => {
    await open("/", every);
    await openPalette("copy role");
    press({ code: "Enter", key: "Enter" });
    await settleUntilQuiet(() => calls);
    expect(done()).toBe(false);
    press({ code: "KeyH", key: "h", altKey: true });
    await settleUntilQuiet(() => calls);
    expect(window.location.pathname).toBe("/");
    expect(done()).toBe(true);
    expect(document.querySelector(".status-notice")).toBeNull();
  });

  it("New user from home keeps its new record open when the list arrives after the command ran", async () => {
    await open("/", every, { slowLists: true });
    await openPalette(en("identity.users.new"));
    act(() => offered().find((o) => o.title === en("identity.users.new"))!.option.click());
    await act(async () => {
      await new Promise((r) => setTimeout(r, 300));
    });
    await settleUntilQuiet(() => calls, done);
    expect(window.location.pathname).toBe("/identity/users/new");
    expect(document.querySelector('input[name="email"]')).not.toBeNull();
  });

  it("a user who may add a branch but to no company (only some branches of it) is not offered New branch", async () => {
    const partial = { ...company, everyBranch: false };
    await open("/", every, { companies: [partial] });
    await openPalette(en("tenancy.branch.new"));
    expect(offered().map((o) => o.title)).not.toContain(en("tenancy.branch.new"));
    await open("/", every);
    await openPalette(en("tenancy.branch.new"));
    expect(offered().map((o) => o.title)).toContain(en("tenancy.branch.new"));
  });

  it("a user who may create a company but works in only some companies, or in none, is not offered New company (critic p02 round 9)", async () => {
    for (const companies of [[{ ...company, everyCompany: false }], []]) {
      await open("/", every, { companies });
      await openPalette(en("tenancy.company.new"));
      expect(offered().map((o) => o.title), `New company with ${companies.length} company rows`).not.toContain(en("tenancy.company.new"));
    }
    await open("/", every);
    await openPalette(en("tenancy.company.new"));
    expect(offered().map((o) => o.title)).toContain(en("tenancy.company.new"));
  });

  it("is found by its words in either language, on an Arabic screen too", async () => {
    await open("/", every, { language: "ar" });
    await openPalette("new user");
    expect(offered()[0]?.title).toBe(translate("ar", "identity.users.new"));
    press({ code: "Escape", key: "Escape" });
    await settle();
    await openPalette("دعوة");
    expect(offered()[0]?.title).toBe(translate("ar", "identity.users.new"));
    press({ code: "Escape", key: "Escape" });
    await settle();
    await openPalette("export branches");
    expect(offered()[0]?.title).toBe(translate("ar", "tenancy.action.printBranches"));
  });
});

describe("the commands of the screen on show", () => {
  it("come first, once each: on the users screen New user, the list's own controls and Print or export", async () => {
    await open("/identity/users", every);
    await openPalette();
    const entries = offered();
    expect(entries[0]?.group).toBe(en("shell.palette.group.here"));
    const here = entries.filter((e) => e.group === en("shell.palette.group.here")).map((e) => e.title);
    for (const title of [en("identity.users.new"), en("lists.shortcut.print"), en("lists.command.search"), en("lists.command.columns"), en("lists.command.views")]) expect(here).toContain(title);
    // Offered once: the module's own New user is the screen's, not a second entry under Actions.
    expect(entries.filter((e) => e.title === en("identity.users.new"))).toHaveLength(1);
    press({ code: "Escape", key: "Escape" });
    await settle();
    const input = await openPalette("new");
    expect(offered()[0]).toMatchObject({ group: en("shell.palette.group.here"), title: en("identity.users.new") });
    press({ code: "Enter", key: "Enter" }, input);
    await settleUntilQuiet(() => calls);
    expect(recordInAddress()).toBe("new");
    // The new user's first field has the focus, as after Alt+N.
    expect(document.activeElement?.getAttribute("name")).toBe("email");
  });

  it("are found by the words of the module action they stand for: \"print compan\" on the companies screen (critic p02 round 10)", async () => {
    await open("/tenancy/companies", every);
    await openPalette("print compan");
    expect(offered()[0]).toMatchObject({ group: en("shell.palette.group.here"), title: en("lists.shortcut.print") });
    // Still offered once: the module's own entry is not listed again under Actions.
    expect(offered().filter((o) => o.title === en("tenancy.action.printCompanies"))).toHaveLength(0);
    press({ code: "Escape", key: "Escape" });
    await settle();
    // And on another screen the module's entry itself is found by the same words.
    await open("/identity/users", every);
    await openPalette("print compan");
    expect(offered()[0]?.title).toBe(en("tenancy.action.printCompanies"));
  });

  it("follow the open record: a role's Copy, a user's sign-in history and Allow sign-in again", async () => {
    await open("/identity/roles?open=r-clerk", every);
    await openPalette("copy");
    expect(offered()[0]).toMatchObject({ group: en("shell.palette.group.here"), title: en("identity.roles.copy") });
    press({ code: "Enter", key: "Enter" });
    await settleUntilQuiet(() => calls);
    expect(document.querySelector("main")!.textContent).toContain(en("identity.roles.copyTitle").split("{")[0]!.trim());
    await open("/identity/users?open=u1", every);
    await openPalette("history");
    const history = offered().find((o) => o.title.includes(en("identity.tab.history")));
    expect(history, "the sign-in history tab").toBeDefined();
    act(() => history!.option.click());
    await settleUntilQuiet(() => calls);
    expect(document.querySelector('[role="tab"][aria-selected="true"]')?.textContent).toBe(en("identity.tab.history"));
    await openPalette("unblock");
    const unblock = offered().find((o) => o.title === en("identity.history.unblock"));
    expect(unblock, "Allow sign-in again").toBeDefined();
    const before = calls.length;
    act(() => unblock!.option.click());
    await settleUntilQuiet(() => calls);
    expect(calls.slice(before).some((c) => c.method === "POST" && c.url === "/api/identity/users/u1/unblock")).toBe(true);
  });
});

describe("a record's commands and its buttons", () => {
  it("the palette offers a user's account actions exactly when the record shows their buttons", async () => {
    const account = [en("identity.reset.open"), en("identity.sessions.revoke"), en("identity.users.delete")];
    const seen = new Set<string>();
    for (const extra of [["identity.users.update"], ["identity.users.resetPassword"], ["identity.users.delete"], ["identity.users.update", "identity.users.delete", "identity.users.resetPassword"]]) {
      await open("/identity/users?open=u1", [...reader, ...extra], { neverSignedIn: true });
      const buttons = [...document.querySelectorAll<HTMLButtonElement>(".id-account .id-actions button")].map((b) => b.textContent ?? "");
      await openPalette();
      const here = offered().filter((o) => o.group === en("shell.palette.group.here")).map((o) => o.title);
      for (const title of account) expect(here.includes(title), `${extra.join(" + ")}: "${title}" offered as its button is shown`).toBe(buttons.includes(title));
      for (const title of here) seen.add(title);
      press({ code: "Escape", key: "Escape" });
      await settle();
    }
    // Not blind: each action was shown, and offered, to someone.
    for (const title of account) expect(seen.has(title), title).toBe(true);
  });
});

describe("a record's commands on every tab", () => {
  // Critic p03 round 10: with a user open on "What they can do" the palette offered no Reset
  // password (the commands followed the Details tab, where their buttons are).
  const account = [en("identity.reset.open"), en("identity.sessions.revoke"), en("identity.users.delete")];
  const showTab = async (key: string) => {
    const tab = [...document.querySelectorAll<HTMLButtonElement>('[role="tab"]')].find((b) => b.textContent === en(key));
    expect(tab, key).toBeDefined();
    act(() => tab!.click());
    await settleUntilQuiet(() => calls);
  };
  const here = () => offered().filter((o) => o.group === en("shell.palette.group.here"));

  it("offers a user's account actions from every tab, exactly as on Details, and to a reader none", async () => {
    for (const tab of ["identity.tab.access", "identity.tab.history"]) {
      for (const [permissions, expected] of [[every, true], [reader, false]] as const) {
        await open("/identity/users?open=u1", permissions, { neverSignedIn: true });
        await showTab(tab);
        await openPalette();
        const titles = here().map((o) => o.title);
        for (const title of account) expect(titles.includes(title), `${en(tab)}, ${permissions.length} permissions: "${title}"`).toBe(expected);
        press({ code: "Escape", key: "Escape" });
        await settle();
      }
    }
  });

  it("Reset password from \"What they can do\" opens Details with the reset's first choice focused; Delete user from the history asks first", async () => {
    await open("/identity/users?open=u1", every, { neverSignedIn: true });
    await showTab("identity.tab.access");
    await openPalette(en("identity.reset.open"));
    const reset = here().find((o) => o.title === en("identity.reset.open"));
    expect(reset).toBeDefined();
    act(() => reset!.option.click());
    await settleUntilQuiet(() => calls);
    expect(document.querySelector('[role="tab"][aria-selected="true"]')?.textContent).toBe(en("identity.tab.details"));
    expect(document.querySelector("fieldset.id-method")).not.toBeNull();
    expect(document.activeElement).toBe(document.querySelector("fieldset.id-method input"));
    // Enter on the focused choice resets, with no Tab to the button (critic p03 round 11).
    const sent = calls.length;
    press({ code: "Enter", key: "Enter" });
    await settleUntilQuiet(() => calls);
    expect(calls.slice(sent).filter((c) => c.method === "POST").map((c) => c.url)).toEqual(["/api/identity/users/u1/password"]);

    await open("/identity/users?open=u1", every, { neverSignedIn: true });
    await showTab("identity.tab.history");
    const before = calls.length;
    await openPalette(en("identity.users.delete"));
    act(() => here().find((o) => o.title === en("identity.users.delete"))!.option.click());
    await settleUntilQuiet(() => calls);
    expect(document.querySelector('[role="tab"][aria-selected="true"]')?.textContent).toBe(en("identity.tab.details"));
    expect(document.querySelector(".id-confirm"), "Delete asks first").not.toBeNull();
    expect(calls.slice(before).filter((c) => c.method !== "GET"), "nothing deleted before the answer").toEqual([]);
  });
});

describe("a module action whose screen does not offer its command", () => {
  it("runs nothing and says so, after a few seconds; a command the screen offers runs at once", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    window.history.replaceState(null, "", "/identity/users");
    const action: ModuleAction = { key: "identity.test", labelKey: "identity.users.new", permission: "identity.users.create", path: "/identity/users", command: "identity.test.never" };
    const results: boolean[] = [];
    const ran: string[] = [];
    function Offers({ id }: { id: string }) {
      useCommand({ id, labelKey: "identity.users.new", groupKey: "identity.shortcuts.group", run: () => ran.push(id) });
      return null;
    }
    view = await render(
      <ShortcutProvider>
        <Offers id="identity.test.offered" />
        <PendingCommand action={action} onDone={(r) => results.push(r)} />
        <PendingCommand action={{ ...action, command: "identity.test.offered" }} onDone={(r) => results.push(r)} />
      </ShortcutProvider>,
    );
    await act(async () => {
      vi.advanceTimersByTime(10);
    });
    expect(ran).toEqual(["identity.test.offered"]);
    expect(results).toEqual([true]);
    await act(async () => {
      vi.advanceTimersByTime(6000);
    });
    expect(results).toEqual([true, false]);
    expect(ran).toEqual(["identity.test.offered"]);
  });
});

/** Runs one palette entry on a fresh screen and accepts whatever it opened (a confirmation, a form):
 * new primary and danger buttons are pressed, as a user going along with it would. Returns the
 * writes that left and whether a new record was opened. */
async function runEntry(screen: Screen, permissions: string[], group: string, title: string): Promise<{ found: boolean; writes: Call[]; newRecord: boolean; unrun: boolean }> {
  await show(screen, permissions);
  await openPalette();
  const entry = offered().find((o) => o.group === group && o.title === title);
  if (!entry) return { found: false, writes: [], newRecord: false, unrun: false };
  const before = calls.length;
  const buttons = new Set(document.querySelectorAll("button"));
  act(() => entry.option.click());
  await settleUntilQuiet(() => calls, done);
  // An action that asks for a record (Copy a role, Allow a user to sign in again): the user goes
  // along with it and chooses the first one.
  if (document.querySelector("[data-pick-prompt]")) {
    await chooseFirstRow();
    await settleUntilQuiet(() => calls, done);
  }
  // A module action whose screen, once open, does not offer its command was offered to a user who
  // may not run it (its screen's own check said no).
  const unrun = !done();
  for (let round = 0; round < 3; round++) {
    const fresh = [...document.querySelectorAll<HTMLButtonElement>("button.primary, button.danger, button[type=submit]")].filter((b) => !buttons.has(b) && !b.disabled);
    if (fresh.length === 0) break;
    for (const button of fresh) {
      buttons.add(button);
      if (button.isConnected) act(() => button.click());
      await settleUntilQuiet(() => calls);
    }
  }
  return { found: true, writes: calls.slice(before).filter((c) => c.method !== "GET" && c.method !== "HEAD"), newRecord: recordInAddress() === "new", unrun };
}

/** A screen, with one of its record's tabs open (the user's sign-in history, where Allow sign-in
 * again is). */
type Screen = { path: string; tab?: string };

async function show(screen: Screen, permissions: string[]) {
  await open(screen.path, permissions);
  if (!screen.tab) return;
  const tab = [...document.querySelectorAll<HTMLButtonElement>('[role="tab"]')].find((b) => b.textContent === en(screen.tab!));
  expect(tab, `${screen.path}: tab ${screen.tab}`).toBeDefined();
  act(() => tab!.click());
  await settleUntilQuiet(() => calls);
}

/** The screens a user meets, each with a record open where it has records. */
const sweptScreens: Screen[] = [
  { path: "/" },
  { path: "/identity/users?open=u1" },
  { path: "/identity/users?open=u1", tab: "identity.tab.history" },
  { path: "/identity/roles?open=r-clerk" },
  { path: "/tenancy/companies?open=c9" },
  { path: "/tenancy/branches?open=b1" },
  { path: `/contacts/contacts?open=${contactId}` },
];

const label = (screen: Screen) => (screen.tab ? `${screen.path} (${en(screen.tab)})` : screen.path);

/** The entries to run on a screen: its own commands ("On this screen") and, on the home screen,
 * the actions offered from anywhere (the shell's and the modules'; the same on every screen, so
 * run once, from home, where each module action opens its screen and runs its command). */
async function entriesOn(screen: Screen, permissions: string[]): Promise<{ group: string; title: string }[]> {
  await show(screen, permissions);
  await openPalette();
  const groups = screen.path === "/" ? [en("shell.palette.group.here"), en("shell.palette.group.actions")] : [en("shell.palette.group.here")];
  // Signing out is the reader's to do and ends the screen: it is not swept.
  return offered()
    .filter((o) => groups.includes(o.group) && o.title !== en("shell.action.signOut"))
    .map(({ group, title }) => ({ group, title }));
}

describe("every palette entry, run by a user who may only read", () => {
  it("sends nothing but reads (and the user's own settings), and opens no new record, on every screen", async () => {
    const problems: string[] = [];
    let swept = 0;
    for (const screen of sweptScreens) {
      for (const { group, title } of await entriesOn(screen, reader)) {
        const result = await runEntry(screen, reader, group, title);
        if (!result.found) continue;
        swept++;
        for (const write of result.writes.filter((w) => !readerMayWrite(w))) problems.push(`${label(screen)}: "${title}" (${group}) sent ${write.method} ${write.url}`);
        if (result.newRecord) problems.push(`${label(screen)}: "${title}" (${group}) opened a new record`);
        if (result.unrun) problems.push(`${label(screen)}: "${title}" (${group}) was offered, but its screen does not offer it to this user`);
      }
    }
    expect(problems).toEqual([]);
    console.log(`palette entries swept for a reader: ${swept}`);
    expect(swept).toBeGreaterThanOrEqual(ratchetMinimum("g2.paletteEntriesSwept"));
  }, 120_000);

  it("the control: the same sweep for a user who may change everything finds the writes the entries make", async () => {
    const found: string[] = [];
    for (const screen of [{ path: "/identity/users?open=u1" }, { path: "/identity/users?open=u1", tab: "identity.tab.history" }, { path: "/identity/roles?open=r-clerk" }]) {
      for (const { group, title } of await entriesOn(screen, every)) {
        const result = await runEntry(screen, every, group, title);
        for (const write of result.writes.filter((w) => !readerMayWrite(w))) found.push(`${write.method} ${new URL(write.url, "http://localhost").pathname}`);
        if (result.newRecord) found.push(`${title}: new record`);
      }
    }
    for (const write of ["POST /api/identity/roles/r-clerk/copy", "DELETE /api/identity/roles/r-clerk", "POST /api/identity/users/u1/password", "POST /api/identity/users/u1/sessions/revoke", "POST /api/identity/users/u1/unblock"])
      expect(found, write).toContain(write);
  }, 120_000);
});

// Tab on a record found in the palette (critic p18 rounds 3 to 8: it offered only Open and Copy the
// name). Each module registers what can be done with its records (extensions `recordActions`); the
// panels every record form offers (history, files) come too. G2: nothing is offered that the user's
// roles do not grant, a command runs only on the record chosen, and a reader who runs every entry
// sends nothing but reads.

/** Every record the mock server's sources answer, whatever is typed ("#abc": records only). */
const foundRecords = ["Salem Clerk", "Contacts clerk", "Falcon Building Materials LLC", "Euro", "Self-check of the job queue", "Purchase order · AN-AJM", "Al Noor Ajman LLC", "Ajman head office"];

/** Opens the palette on `path`, finds the records, puts the one titled `record` first and presses Tab: the titles offered. */
async function tabOn(path: string, permissions: string[], record: string, options: { language?: "en" | "ar" } = {}): Promise<Offered[]> {
  await open(path, permissions, options);
  await openPalette("#abc");
  await settleUntilQuiet(() => calls, () => offered().some((o) => o.title === record));
  const entry = offered().find((o) => o.title === record);
  expect(entry, `record ${record} found`).toBeDefined();
  act(() => entry!.option.dispatchEvent(new MouseEvent("mousemove", { bubbles: true })));
  const input = palette()!.querySelector<HTMLInputElement>('input[role="combobox"]')!;
  press({ code: "Tab", key: "Tab" }, input);
  await settleUntilQuiet(() => calls);
  return offered();
}

/** Runs the record action titled `title` of `record` and goes along with whatever it opens; the writes that left. */
async function runRecordAction(path: string, permissions: string[], record: string, title: string): Promise<{ found: boolean; writes: Call[]; unrun: boolean; newRecord: boolean }> {
  const entries = await tabOn(path, permissions, record);
  const entry = entries.find((o) => o.title === title);
  if (!entry) return { found: false, writes: [], unrun: false, newRecord: false };
  const before = calls.length;
  const buttons = new Set(document.querySelectorAll("button"));
  act(() => entry.option.click());
  await settleUntilQuiet(() => calls, done);
  const unrun = !done() || document.querySelector(".status-notice[role=status]:not([data-pick-prompt])")?.textContent?.includes(title) === true;
  for (let round = 0; round < 3; round++) {
    const fresh = [...document.querySelectorAll<HTMLButtonElement>("button.primary, button.danger, button[type=submit]")].filter((b) => !buttons.has(b) && !b.disabled);
    if (fresh.length === 0) break;
    for (const button of fresh) {
      buttons.add(button);
      if (button.isConnected) act(() => button.click());
      await settleUntilQuiet(() => calls);
    }
  }
  return { found: true, writes: calls.slice(before).filter((c) => c.method !== "GET" && c.method !== "HEAD"), unrun, newRecord: recordInAddress() === "new" };
}

/** The entries Tab adds to Open and Copy the name. */
const beyondOpenAndCopy = (entries: Offered[], record: string) =>
  entries.map((e) => e.title).filter((t) => t !== en("shell.palette.record.copy") && t !== translate("en", "shell.palette.record.open", { name: record }));

describe("record actions in the command palette (Tab on a record)", () => {
  // E-mail and call hand a mailto: or tel: address to the browser: recorded here, not followed.
  let opened: string[] = [];
  beforeEach(() => {
    opened = [];
    vi.spyOn(window, "open").mockImplementation((url) => {
      opened.push(String(url));
      return null;
    });
  });
  afterEach(() => vi.restoreAllMocks());

  it("Write an e-mail and Call hand the contact's address and number to the browser; a contact with no TRN has no Copy the TRN", async () => {
    await runRecordAction("/", every, "Falcon Building Materials LLC", "Write an e-mail to Falcon Building Materials LLC");
    await runRecordAction("/", every, "Falcon Building Materials LLC", "Call Falcon Building Materials LLC");
    expect(opened).toEqual(["mailto:accounts@falcon.example", "tel:+97145550100"]);
    expect(window.location.pathname, "the page stays where it was").toBe("/");
    expect(beyondOpenAndCopy(await tabOn("/", every, "Falcon Building Materials LLC"), "Falcon Building Materials LLC")).not.toContain("Copy the TRN");
    const copyTrn = extensions.recordActions.filter((a) => a.key === "contacts.record.copyTrn");
    const found = (data: Record<string, unknown>) => offeredRecordActions(copyTrn, "contacts.contacts", { id: "c", title: "C", data }, () => true).length;
    expect(found({ trn: "100234567891234" })).toBe(1);
    expect(found({ trn: null })).toBe(0);
  }, 60_000);

  it("every record action is declared whole: a permission, a kind of record some source finds, its name and words in English and Arabic, a command or a run", () => {
    const actions = extensions.recordActions;
    expect(actions.length).toBeGreaterThanOrEqual(ratchetMinimum("g2.paletteRecordActionsChecked"));
    const kinds = new Set(extensions.palette.map((s) => s.type).filter(Boolean));
    for (const action of actions) {
      expect(action.permission, action.key).toMatch(/^[a-z]+\.[a-zA-Z]+\.[a-zA-Z]+$/);
      expect(kinds.has(action.type), `${action.key}: ${action.type} is found by a palette source`).toBe(true);
      expect(Boolean(action.command) !== Boolean(action.run), `${action.key}: a command or a run`).toBe(true);
      for (const key of [action.labelKey, action.keywordsKey].filter((k): k is string => Boolean(k))) {
        expect(translate("en", key), `${action.key}: ${key} in English`).not.toBe(key);
        expect(translate("ar", key), `${action.key}: ${key} in Arabic`).not.toBe(key);
        expect(translate("ar", key), `${action.key}: ${key} translated`).not.toBe(translate("en", key));
      }
    }
    // The panels the palette offers on a record are named in both languages too.
    for (const panel of extensions.record.filter((p) => p.paletteLabelKey)) {
      expect(translate("ar", panel.paletteLabelKey!), panel.key).not.toBe(translate("en", panel.paletteLabelKey!));
    }
    // Every kind of record that opens a record form names its kind, so Tab on it offers what that form offers.
    for (const source of extensions.palette.filter((s) => ["contacts.contacts", "identity.users", "identity.roles", "currency.currencies", "jobs.jobs", "numbering.sequences", "tenancy.companies", "tenancy.branches"].includes(s.key))) {
      expect(source.type, `${source.key} names the kind of its records`).toBe(source.key);
    }
  });

  it("every command a record action runs is registered by a record's form for that record (with `record`), so it can run on no other", () => {
    const files = import.meta.glob("../../**/*.tsx", { query: "?raw", import: "default", eager: true }) as Record<string, string>;
    const blocks = Object.entries(files)
      .filter(([path]) => !path.includes(".test."))
      .flatMap(([path, text]) => [...text.matchAll(/use(?:Command|Shortcut)\(\{([\s\S]*?)\}\);/g)].map((m) => ({ path, body: m[1]! })));
    const commands = extensions.recordActions.flatMap((a) => [a.command, a.then]).filter((c): c is string => Boolean(c));
    commands.push(...extensions.record.filter((p) => p.paletteLabelKey).map((p) => p.paletteCommand ?? `forms.panel.${p.key}.show`));
    expect(commands.length).toBeGreaterThan(0);
    for (const command of new Set(commands)) {
      const registering = blocks.filter(({ body }) => {
        const literal = new RegExp(`\\bid:[^\\n]*"${command.replace(/\./g, "\\.")}"`).test(body);
        const template = (/^forms\.tab\./.test(command) && /id:\s*`forms\.tab\.\$\{tabKey\}`/.test(body)) || (/^forms\.panel\..+\.show$/.test(command) && /id:\s*`forms\.panel\.\$\{item\.key\}\.show`/.test(body));
        return literal || template;
      });
      expect(registering.length, `${command} is registered somewhere`).toBeGreaterThan(0);
      for (const { path, body } of registering) expect(/\brecord(?::|,|\s*\})/.test(body), `${command} in ${path} names the record it acts on`).toBe(true);
    }
  });

  it("offers a record action only with its permission and each of its requires: the filter, for every action", () => {
    const record: PaletteItem = { id: "r1", title: "A record", path: "/somewhere?open=r1" };
    for (const action of extensions.recordActions) {
      const plain = { ...action, when: undefined };
      const all = (p: string) => p.length > 0;
      expect(offeredRecordActions([plain], action.type, record, all).map((a) => a.key), action.key).toEqual([action.key]);
      expect(offeredRecordActions([plain], action.type, record, (p) => p !== action.permission), `${action.key} without ${action.permission}`).toEqual([]);
      for (const further of action.requires ?? []) expect(offeredRecordActions([plain], action.type, record, (p) => p !== further), `${action.key} without ${further}`).toEqual([]);
      expect(offeredRecordActions([plain], `${action.type}.other`, record, all), `${action.key} on another kind`).toEqual([]);
      if (action.command) expect(offeredRecordActions([plain], action.type, { ...record, path: undefined }, all), `${action.key} with no record to open`).toEqual([]);
    }
  });

  it("Tab on a user, a role, a contact, a currency: what each record's form offers this user, in English and Arabic", async () => {
    const user = beyondOpenAndCopy(await tabOn("/", every, "Salem Clerk"), "Salem Clerk");
    expect(user).toEqual(expect.arrayContaining(["Reset the password of Salem Clerk…", "Sign Salem Clerk out everywhere", "Show the sign-in history of Salem Clerk", "Write an e-mail to Salem Clerk", "Copy the e-mail address", "Show the files"]));
    // Salem has signed in: he is made inactive, never deleted.
    expect(user).not.toContain("Delete Salem Clerk");
    expect(beyondOpenAndCopy(await tabOn("/", every, "Contacts clerk"), "Contacts clerk")).toEqual(expect.arrayContaining(["Copy the role Contacts clerk", "Delete the role Contacts clerk"]));
    expect(beyondOpenAndCopy(await tabOn("/", every, "Falcon Building Materials LLC"), "Falcon Building Materials LLC")).toEqual(
      expect.arrayContaining(["Write an e-mail to Falcon Building Materials LLC", "Call Falcon Building Materials LLC", "Copy the e-mail address", "Archive Falcon Building Materials LLC", "Show the files"]),
    );
    expect(beyondOpenAndCopy(await tabOn("/", every, "Euro"), "Euro")).toEqual(expect.arrayContaining(["Add a rate for Euro", "Show the rates of Euro"]));
    // In Arabic: the same actions, named in Arabic.
    const arUser = (await tabOn("/", every, "Salem Clerk", { language: "ar" })).map((o) => o.title);
    expect(arUser).toEqual(expect.arrayContaining([translate("ar", "identity.record.signOut", { name: "Salem Clerk" }), translate("ar", "identity.record.copyEmail"), translate("ar", "attachments.palette.show")]));
    expect(arUser.filter((t) => /[A-Za-z]{3,}/.test(t.replace("Salem Clerk", "")))).toEqual([]);
  }, 60_000);

  it("offers a reader nothing that changes a record: no reset, sign-out, delete, copy, archive, new rate, run again or cancel", async () => {
    const changing = /Reset|Sign .* out|Delete|Copy the role|Archive|Restore|Add a rate|Run .* again|Cancel/;
    for (const record of foundRecords) {
      const titles = beyondOpenAndCopy(await tabOn("/", reader, record), record);
      expect(titles.filter((t) => changing.test(t)), record).toEqual([]);
    }
  }, 60_000);

  it("runs a record's command only for the record chosen, never the same command of another record on show", async () => {
    let ran = "";
    function Record({ id }: { id: string }) {
      useCommand({ id: "test.record.do", labelKey: "shell.action.print", groupKey: "shell.shortcuts.group.general", record: id, run: () => (ran = id) });
      return null;
    }
    let result: boolean | undefined;
    const action: ModuleAction = { key: "test.do", labelKey: "shell.action.print", permission: "x.y.z", path: window.location.pathname, command: "test.record.do" };
    const first = await render(
      <ShortcutProvider>
        <Record id="A" />
        <PendingCommand action={action} record="B" onDone={(r) => (result = r)} />
      </ShortcutProvider>,
    );
    await settle();
    await act(async () => {
      await new Promise((r) => setTimeout(r, 50));
    });
    expect(ran, "record A's command did not run for record B").toBe("");
    expect(result).toBeUndefined();
    first.unmount();
    await render(
      <ShortcutProvider>
        <Record id="B" />
        <PendingCommand action={action} record="B" onDone={(r) => (result = r)} />
      </ShortcutProvider>,
    );
    await settle();
    await act(async () => {
      await new Promise((r) => setTimeout(r, 50));
    });
    expect(ran).toBe("B");
    expect(result).toBe(true);
  });

  it("every entry Tab offers a reader on every record sends nothing but reads, opens no new record, and runs (none is offered that the record's form then refuses)", async () => {
    const problems: string[] = [];
    let swept = 0;
    for (const record of foundRecords) {
      const titles = beyondOpenAndCopy(await tabOn("/", reader, record), record);
      for (const title of titles) {
        const result = await runRecordAction("/", reader, record, title);
        if (!result.found) continue;
        swept++;
        for (const write of result.writes.filter((w) => !readerMayWrite(w))) problems.push(`${record}: "${title}" sent ${write.method} ${write.url}`);
        if (result.newRecord) problems.push(`${record}: "${title}" opened a new record`);
        if (result.unrun) problems.push(`${record}: "${title}" was offered, but the record's form did not run it`);
      }
    }
    expect(problems).toEqual([]);
    console.log(`record actions swept for a reader: ${swept}`);
    expect(swept).toBeGreaterThanOrEqual(ratchetMinimum("g2.paletteRecordEntriesSwept"));
  }, 180_000);

  it("from home, Sign … out everywhere opens the user chosen and signs that user out", async () => {
    const entry = (await tabOn("/", every, "Salem Clerk")).find((o) => o.title === "Sign Salem Clerk out everywhere");
    expect(entry).toBeDefined();
    const before = calls.length;
    act(() => entry!.option.click());
    await settleUntilQuiet(() => calls, done);
    expect(done()).toBe(true);
    expect(window.location.pathname).toBe("/identity/users");
    expect(recordInAddress()).toBe("u1");
    expect(calls.slice(before).filter((c) => c.method !== "GET").map((w) => `${w.method} ${new URL(w.url, "http://localhost").pathname}`)).toEqual(["POST /api/identity/users/u1/sessions/revoke"]);
  }, 60_000);

  it("the control: a user who may change everything, running the same entries, makes the writes the record's own buttons make, on the record chosen", async () => {
    const found: string[] = [];
    const problems: string[] = [];
    // Run with the record already on show, so the buttons its command brings up are the new ones.
    const screens: [string, string][] = [["Salem Clerk", "/identity/users?open=u1"], ["Contacts clerk", "/identity/roles?open=r-clerk"], ["Falcon Building Materials LLC", `/contacts/contacts?open=${contactId}`]];
    for (const [record, path] of screens) {
      const titles = beyondOpenAndCopy(await tabOn(path, every, record), record);
      for (const title of titles) {
        const result = await runRecordAction(path, every, record, title);
        if (result.unrun) problems.push(`${record}: "${title}" did not run`);
        for (const write of result.writes.filter((w) => !readerMayWrite(w))) found.push(`${write.method} ${new URL(write.url, "http://localhost").pathname}`);
      }
    }
    expect(problems).toEqual([]);
    for (const write of ["POST /api/identity/users/u1/password", "POST /api/identity/users/u1/sessions/revoke", "POST /api/identity/roles/r-clerk/copy", "DELETE /api/identity/roles/r-clerk", `POST /api/contacts/contacts/${contactId}/archive`])
      expect(found, write).toContain(write);
  }, 180_000);
});
