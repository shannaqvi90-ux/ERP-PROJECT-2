import { act } from "react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { recordInAddress } from "../../kernel/router";
import { mockFetch, render, type Rendered } from "../../test/render";
import { type Call, readerMayWrite, settleUntilQuiet, sweepKeys, sweepTimeLimit } from "../../test/keySweep";
import { App } from "../shell/App";
import { delegationRow, demo, demoRow, recordTypes, request, requestRow, rule, ruleRow } from "./testing";

// G2 on screen for the approvals screens, by keyboard: the whole app is shown to a user who may read approvals (and see
// their inbox) and decide, change or send nothing; on each screen, with a record open and on the list alone, and again with every
// row chosen, every key a keyboard has is pressed alone and with every modifier and every control the keyboard reaches is activated:
// no request other than a read leaves, and no key approves, rejects, recalls, sends a record for approval or opens a new rule, stand-in
// or purchase request. The control: a user who may decide finds the approve key's write.

let view: Rendered | undefined;
let calls: Call[] = [];

beforeEach(() => localStorage.clear());
afterEach(() => closeView());

function closeView() {
  view?.unmount();
  view = undefined;
}

const reads = ["approvals.rules.read", "approvals.requests.read", "approvals.inbox.read", "approvals.delegations.read", "approvals.demo.read"];

const session = (permissions: string[]) => ({
  authenticated: true,
  user: { id: "u1", email: "viewer@alnoor.example", displayName: "Huda Viewer", language: "en" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م" },
  permissions,
  menu: [
    { key: "approvals.inbox", labelKey: "approvals.menu.inbox", path: "/approvals/inbox", group: "work" },
    { key: "approvals.requests", labelKey: "approvals.menu.requests", path: "/approvals/requests", group: "work" },
    { key: "approvals.rules", labelKey: "approvals.menu.rules", path: "/approvals/rules", group: "settings" },
    { key: "approvals.delegations", labelKey: "approvals.menu.delegations", path: "/approvals/delegations", group: "settings" },
    { key: "approvals.demo", labelKey: "approvals.menu.demo", path: "/approvals/demo", group: "work" },
  ],
  expiresAt: null,
});

const column = (key: string, labelKey: string, type = "text") => ({
  key, labelKey, type, sortable: true, filterable: true, groupable: false, aggregate: false, hidden: false, choices: [], operators: ["eq", "contains"],
});
const definition = (key: string, endpoint: string, first: string, labelKey: string) => ({
  key, labelKey: `${key}.title`, endpoint, columns: [column(first, labelKey)], searchFields: [first], defaultSort: first, presets: [], canShare: false, maxTake: 200,
});

const lists: Record<string, [string, string, string]> = {
  "approvals.inbox": ["/api/approvals/inbox", "recordTitleEn", "approvals.request.record"],
  "approvals.requests": ["/api/approvals/requests", "recordTitleEn", "approvals.request.record"],
  "approvals.rules": ["/api/approvals/rules", "ruleName", "approvals.rule.name"],
  "approvals.delegations": ["/api/approvals/delegations", "delegationNote", "approvals.delegation.note"],
  "approvals.demo": ["/api/approvals/demo", "demoTitle", "approvals.demo.name"],
};

async function open(path: string, permissions: string[]): Promise<Call[]> {
  closeView();
  window.history.replaceState(null, "", path);
  const canDecide = permissions.includes("approvals.requests.decide");
  calls = mockFetch((method, url) => {
    const p = new URL(url, "http://localhost").pathname;
    if (url === "/api/auth/session") return { status: 200, body: session(permissions) };
    if (method === "POST" && canDecide && p === "/api/approvals/requests/r1/approve") return { status: 200, body: { ...request(), status: "approved", canDecide: false } };
    if (method !== "GET") return { status: 403, body: { code: "forbidden", title: "Not allowed." } };
    const definitionKey = /^\/api\/lists\/([\w.]+)\/definition$/.exec(p)?.[1];
    if (definitionKey && lists[definitionKey]) {
      const [endpoint, first, label] = lists[definitionKey]!;
      return { status: 200, body: definition(definitionKey, endpoint, first, label) };
    }
    if (p.endsWith("/views")) return { status: 200, body: { items: [] } };
    if (p === "/api/approvals/inbox" || p === "/api/approvals/requests") return { status: 200, body: { items: [requestRow()], total: 1, next: null } };
    if (p === "/api/approvals/inbox/r1" || p === "/api/approvals/requests/r1") return { status: 200, body: { ...request(), canDecide: canDecide } };
    if (p === "/api/approvals/rules") return { status: 200, body: { items: [ruleRow()], total: 1, next: null } };
    if (p === "/api/approvals/rules/l1") return { status: 200, body: { ...rule(), canUpdate: false } };
    if (p === "/api/approvals/record-types") return { status: 200, body: recordTypes() };
    if (p === "/api/approvals/delegations") return { status: 200, body: { items: [delegationRow()], total: 1, next: null } };
    if (p === "/api/approvals/delegations/d1") return { status: 200, body: { ...delegationRow(), canUpdate: false } };
    if (p === "/api/approvals/demo") return { status: 200, body: { items: [demoRow()], total: 1, next: null } };
    if (p === "/api/approvals/demo/m1") return { status: 200, body: { ...demo(), canUpdate: false } };
    if (p === "/api/approvals/requests/for-record") return { status: 200, body: { latest: null, canSubmit: false, locked: false } };
    return { status: 404, body: {} };
  });
  view = await render(<App language="en" />);
  await settleUntilQuiet(() => calls, () => view?.container.querySelector("main h1, main h2, main [role=grid]") != null);
  return calls;
}

const here = () => window.location.pathname + window.location.search;

const grid = () => view?.container.querySelector<HTMLElement>("main [role=grid]") ?? null;

/** Every row of the list chosen, as Ctrl+A on the list does. */
const allRowsChosen = {
  name: "every row chosen",
  enter: () => {
    const g = grid();
    if (!g || view!.container.querySelector(".list-selectionbar")) return;
    g.focus();
    act(() => {
      g.dispatchEvent(new KeyboardEvent("keydown", { bubbles: true, cancelable: true, ctrlKey: true, key: "a", code: "KeyA" }));
    });
  },
};

async function sweep(path: string, permissions = reads, exhaustive = false) {
  await open(path, permissions);
  expect(view!.container.querySelector("main"), `${path} shows its screen`).not.toBeNull();
  const list = !path.includes("open=") && grid() !== null;
  return sweepKeys({
    exhaustive,
    calls,
    shown: () => here() === path && view?.container.querySelector("main") !== null,
    reopen: () => open(path, permissions),
    targets: [() => view!.container.querySelector<HTMLElement>("main h2[tabindex], main h1, main [role=grid], main table") ?? null],
    states: list ? [allRowsChosen] : [],
    allowed: readerMayWrite,
    forbidden: () => (recordInAddress() === "new" ? "a new record offered to a user who may not add one" : null),
  });
}

describe("approvals screens by keyboard, for a user who may read them and change nothing", () => {
  for (const path of [
    "/approvals/inbox?open=r1", "/approvals/requests?open=r1", "/approvals/rules?open=l1", "/approvals/delegations?open=d1", "/approvals/demo?open=m1",
    "/approvals/inbox", "/approvals/requests", "/approvals/rules", "/approvals/delegations", "/approvals/demo",
  ]) {
    it(`${path}: no key, and no control the keyboard reaches, sends anything but reads`, async () => {
      expect(await sweep(path)).toEqual([]);
    }, sweepTimeLimit);
  }

  it("the control: the same sweep for a user who may decide finds the approve key's write", async () => {
    const found = await sweep("/approvals/inbox?open=r1", [...reads, "approvals.requests.decide"], true);
    const keys = new Set(found.filter((w) => w.method === "POST" && w.url === "/api/approvals/requests/r1/approve").map((w) => w.key.split(" ")[0]));
    expect(keys).toContain("Alt+KeyV");
  }, sweepTimeLimit);
});
