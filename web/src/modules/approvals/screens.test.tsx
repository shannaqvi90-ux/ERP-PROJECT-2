import { act } from "react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { mockFetch, render, setInput, type Rendered } from "../../test/render";
import { settleUntilQuiet, type Call } from "../../test/keySweep";
import { App } from "../shell/App";
import { approvedRequest, demo, demoRow, recordTypes, request, requestRow, rule, ruleRow } from "./testing";

let view: Rendered | undefined;
let calls: (Call & { body: unknown })[] = [];

beforeEach(() => localStorage.clear());
afterEach(() => {
  view?.unmount();
  view = undefined;
});

const decider = ["approvals.inbox.read", "approvals.requests.read", "approvals.requests.decide", "approvals.requests.submit", "approvals.rules.read", "approvals.rules.create", "approvals.rules.update", "approvals.demo.read", "approvals.demo.update"];

const session = (permissions: string[], language: "en" | "ar") => ({
  authenticated: true,
  user: { id: "u1", email: "admin@alnoor.example", displayName: "Mariam Al Mansoori", language, numerals: "latn" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م" },
  permissions,
  menu: [{ key: "approvals.inbox", labelKey: "approvals.menu.inbox", path: "/approvals/inbox", group: "work" }],
  expiresAt: null,
});

const column = (key: string, labelKey: string, type: string, extra: object = {}) => ({
  key, labelKey, type, sortable: false, filterable: false, groupable: false, aggregate: false, hidden: false, choices: [], operators: ["eq"], ...extra,
});
const requestsList = (key: string, endpoint: string) => ({
  key, labelKey: `${key}.title`, endpoint,
  columns: [column("recordTitleEn", "approvals.request.record", "text", { arabicField: "recordTitleAr" }), column("requestAmount", "approvals.request.amount", "money", { currencyField: "requestCurrency" }), column("requestCurrency", "approvals.request.currency", "text", { hidden: true })],
  searchFields: ["recordTitleEn"], defaultSort: "submittedAt", presets: [], canShare: false, maxTake: 200,
});

async function open(path: string, permissions = decider, language: "en" | "ar" = "en", override?: (method: string, path: string, body: unknown) => { status: number; body?: unknown } | undefined) {
  view?.unmount();
  window.history.replaceState(null, "", path);
  calls = mockFetch((method, url, body) => {
    const p = new URL(url, "http://localhost").pathname;
    const custom = override?.(method, p, body);
    if (custom) return custom;
    if (url === "/api/auth/session") return { status: 200, body: session(permissions, language) };
    if (p === "/api/lists/approvals.inbox/definition") return { status: 200, body: requestsList("approvals.inbox", "/api/approvals/inbox") };
    if (p === "/api/lists/approvals.requests/definition") return { status: 200, body: requestsList("approvals.requests", "/api/approvals/requests") };
    if (p === "/api/lists/approvals.rules/definition") return { status: 200, body: { ...requestsList("approvals.rules", "/api/approvals/rules"), columns: [column("ruleName", "approvals.rule.name", "text")], searchFields: ["ruleName"], defaultSort: "ruleName" } };
    if (p === "/api/lists/approvals.demo/definition") return { status: 200, body: { ...requestsList("approvals.demo", "/api/approvals/demo"), columns: [column("demoTitle", "approvals.demo.name", "text")], searchFields: ["demoTitle"], defaultSort: "demoTitle" } };
    if (p === "/api/approvals/rules") return { status: 200, body: { items: [ruleRow()], total: 1, next: null } };
    if (p === "/api/approvals/demo") return { status: 200, body: { items: [demoRow()], total: 1, next: null } };
    if (p === "/api/approvals/requests/for-record") return { status: 200, body: { latest: null, canSubmit: true, locked: false } };
    if (p.endsWith("/views")) return { status: 200, body: { items: [] } };
    if (p === "/api/approvals/inbox" || p === "/api/approvals/requests") return { status: 200, body: { items: [requestRow()], total: 1, next: null } };
    if (p === "/api/approvals/inbox/r1" || p === "/api/approvals/requests/r1") return { status: 200, body: request() };
    if (p === "/api/approvals/rules/l1") return { status: 200, body: rule() };
    if (p === "/api/approvals/record-types") return { status: 200, body: recordTypes() };
    if (p === "/api/approvals/demo/m1") return { status: 200, body: demo() };
    if (process.env.DBG) console.log("404", method, p);
    return { status: 404, body: {} };
  }) as typeof calls;
  view = await render(<App language={language} />);
  await settleUntilQuiet(() => calls, () => view?.container.querySelector("main h1, main h2") != null);
  await settleUntilQuiet(() => calls, () => view?.container.querySelector("[data-testid=decide], [data-testid=request-status]") != null || !path.includes("open="));
  if (process.env.DBG) console.log(JSON.stringify(calls.map((c) => `${c.method} ${c.url}`)));
}

const byTestId = (id: string) => view!.container.querySelector<HTMLElement>(`[data-testid=${id}]`);

function setText(area: HTMLTextAreaElement, value: string) {
  const setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, "value")!.set!;
  act(() => {
    setter.call(area, value);
    area.dispatchEvent(new Event("input", { bubbles: true }));
  });
}

describe("the approvals inbox", () => {
  it("opens a waiting request ready to decide: one click approves it, with no dialog in between", async () => {
    await open("/approvals/inbox?open=r1", decider, "en", (method, p) => (method === "POST" && p === "/api/approvals/requests/r1/approve" ? { status: 200, body: approvedRequest() } : undefined));
    expect(byTestId("decide")).not.toBeNull();
    expect(view!.container.textContent).toContain("Office chairs");
    expect(view!.container.textContent).toContain("Administrator approval");
    await act(async () => byTestId("approve")!.click());
    await settleUntilQuiet(() => calls, () => calls.some((c) => c.method === "POST"));
    const post = calls.filter((c) => c.method === "POST");
    expect(post).toHaveLength(1);
    expect(post[0]!.url).toBe("/api/approvals/requests/r1/approve");
    await settleUntilQuiet(() => calls, () => byTestId("decide") === null);
    expect(byTestId("decide")).toBeNull();
    expect(byTestId("request-status")!.textContent).toBe("Approved");
  });

  it("will not reject without a reason, and sends the reason when there is one", async () => {
    await open("/approvals/inbox?open=r1", decider, "en", (method, p) => (method === "POST" && p === "/api/approvals/requests/r1/reject" ? { status: 200, body: { ...request(), status: "rejected", canDecide: false, decisionComment: "Too dear" } } : undefined));
    await act(async () => byTestId("reject")!.click());
    expect(calls.filter((c) => c.method === "POST")).toHaveLength(0);
    expect(view!.container.textContent).toContain("Say why you reject it");
    setText(view!.container.querySelector<HTMLTextAreaElement>("[data-testid=decide] textarea")!, "Too dear");
    await act(async () => byTestId("reject")!.click());
    await settleUntilQuiet(() => calls, () => calls.some((c) => c.method === "POST"));
    expect((calls.find((c) => c.method === "POST")!.body as { comment: string }).comment).toBe("Too dear");
  });

  it("shows no decision to someone the request does not wait for", async () => {
    await open("/approvals/requests?open=r1", decider, "en", (method, p) => (p === "/api/approvals/requests/r1" && method === "GET" ? { status: 200, body: { ...request(), canDecide: false } } : undefined));
    expect(byTestId("decide")).toBeNull();
    expect(view!.container.textContent).toContain("Waiting");
  });

  it("reads in Arabic, with the record, the amount and the steps in the screen's language", async () => {
    await open("/approvals/inbox?open=r1", decider, "ar");
    expect(view!.container.textContent).toContain("كراسي مكتب");
    expect(view!.container.textContent).toContain("موافقة");
    expect(view!.container.textContent).toContain("مريم المنصوري");
    expect(view!.container.querySelector("html, [dir=rtl]") ?? document.documentElement.dir).toBeTruthy();
  });
});

describe("approval rules and demo purchase requests", () => {
  it("shows a rule with its steps and approvers", async () => {
    await open("/approvals/rules?open=l1");
    await settleUntilQuiet(() => calls, () => (view!.container.textContent ?? "").includes("Administrator"));
    expect(view!.container.textContent).toContain("Administrator");
    expect(view!.container.querySelectorAll(".ap-editor-step")).toHaveLength(1);
  });

  it("saves a rule with its step's approvers as role and person ids and the amount as read", async () => {
    await open("/approvals/rules?open=l1", decider, "en", (method, p, body) =>
      method === "PUT" && p === "/api/approvals/rules/l1" ? { status: 200, body: { ...rule(), ruleName: (body as { ruleName: string }).ruleName, version: 3 } } : undefined);
    await settleUntilQuiet(() => calls, () => (view!.container.textContent ?? "").includes("Administrator"));
    const name = view!.container.querySelector<HTMLInputElement>('.list-record [name="ruleName"]')!;
    setInput(name, "Purchases from AED 5,000");
    await act(async () => {
      name.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", code: "Enter", bubbles: true, cancelable: true }));
      await new Promise((r) => setTimeout(r, 0));
    });
    await settleUntilQuiet(() => calls, () => calls.some((c) => c.method === "PUT"));
    const put = calls.find((c) => c.method === "PUT" && c.url === "/api/approvals/rules/l1");
    expect(put?.body).toMatchObject({ ruleName: "Purchases from AED 5,000", conditionKind: "amountAtLeast", thresholdValue: "5000", version: 2, steps: [{ stepName: "Administrator approval", mode: "any", roleIds: ["ro1"], userIds: [] }] });
    expect((put?.body as { steps: object[] }).steps[0]).not.toHaveProperty("approvers");
  });

  it("a draft demo purchase request offers to be sent for approval", async () => {
    await open("/approvals/demo?open=m1");
    await settleUntilQuiet(() => calls, () => (view!.container.textContent ?? "").includes("Send for approval"));
    expect(view!.container.textContent).toContain("Office chairs");
    expect(view!.container.textContent).toContain("Send for approval");
    expect(calls.some((c) => c.url.startsWith("/api/approvals/requests/for-record?recordType=approvals.demo_requests&recordId=m1"))).toBe(true);
  });
});
