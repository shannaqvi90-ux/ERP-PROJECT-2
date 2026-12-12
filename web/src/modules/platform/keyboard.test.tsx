import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { I18nProvider } from "../../kernel/i18n";
import { mockFetch, render, type Rendered } from "../../test/render";
import { type Call, readerMayWrite, settleUntilQuiet, sweepKeys, sweepTimeLimit } from "../../test/keySweep";
import { OperatorApp } from "./operator/OperatorApp";

// G2 on screen for the platform operator console (p17), by keyboard: an operator who may only look presses every key, alone and
// with every modifier, on the workspace list and in a workspace's panel, and nothing but reads and their own sign-out leaves,
// and no change is offered. The control: an operator who may change finds the changes offered.

let view: Rendered | undefined;
let calls: Call[] = [];

beforeEach(() => localStorage.clear());
afterEach(() => {
  view?.unmount();
  view = undefined;
});

const workspace = {
  code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م", state: "active", planKey: "full", planNameEn: "Full", planNameAr: "الكاملة", source: "operator",
  modules: ["demo"], limits: [{ limit: "users", max: null, used: 12 }, { limit: "storage", max: null, used: 2048 }], closedAt: null, retentionUntil: null, deletionDue: false, licenceValidUntil: null,
};

async function open(permissions: string[]): Promise<Call[]> {
  view?.unmount();
  const canChange = permissions.includes("operator.console.manage");
  calls = mockFetch((method, url) => {
    if (url === "/api/operator/session" && method === "GET") return { status: 200, body: { email: "op@platform.example", displayName: "Operator", language: "en", permissions } };
    if (method !== "GET") return canChange ? { status: 200, body: workspace } : { status: 403, body: { code: "operator.forbidden", title: "Not allowed." } };
    if (url === "/api/operator/workspaces") return { status: 200, body: { workspaces: [workspace], defaultRetentionDays: null } };
    if (url === "/api/operator/workspaces/alnoor")
      return { status: 200, body: { workspace, modules: [{ name: "demo", nameEn: "Team notes", nameAr: "ملاحظات الفريق", core: false, on: true, requires: [] }], events: [] } };
    if (url === "/api/operator/plans") return { status: 200, body: { plans: [{ key: "full", nameEn: "Full", nameAr: "الكاملة", modules: ["demo"], maxUsers: null, maxStorageBytes: null }], modules: [] } };
    if (url === "/api/operator/events") return { status: 200, body: { events: [] } };
    if (url === "/api/operator/deletions") return { status: 200, body: { deletions: [] } };
    return { status: 404, body: {} };
  });
  view = await render(
    <I18nProvider initial="en">
      <OperatorApp />
    </I18nProvider>,
  );
  await settleUntilQuiet(() => calls, () => view?.container.querySelector("main h1") != null);
  return calls;
}

const offered = () =>
  view!.container.querySelector(".operator-actions, [aria-keyshortcuts='Alt+N']") ?? document.querySelector("[role=dialog] .operator-actions, [role=dialog] form input[dir=rtl]")
    ? "a change is offered"
    : null;

async function sweep(permissions: string[], exhaustive = false) {
  await open(permissions);
  return sweepKeys({
    exhaustive,
    calls,
    shown: () => view?.container.querySelector("main") != null,
    reopen: () => open(permissions),
    targets: [() => view!.container.querySelector<HTMLElement>("main h1"), () => view!.container.querySelector<HTMLElement>("button[data-workspace]")],
    // Signing out is the operator's own and always allowed.
    allowed: (call) => readerMayWrite(call) || (call.method === "POST" && call.url === "/api/operator/session/sign-out"),
    forbidden: offered,
  });
}

describe("operator console by keyboard, for an operator who may only look", () => {
  it("no key, and no control the keyboard reaches, sends anything but reads, and no change is offered", async () => {
    expect(await sweep(["operator.console.read"])).toEqual([]);
  }, sweepTimeLimit);

  it("the control: the same sweep for an operator who may change finds the changes offered", async () => {
    const found = await sweep(["operator.console.read", "operator.console.manage"], true);
    expect(found.some((w) => w.method === "OFFERED" || w.method === "POST")).toBe(true);
  }, sweepTimeLimit);
});
