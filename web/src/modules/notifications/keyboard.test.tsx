import { act } from "react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { mockFetch, render, type Rendered } from "../../test/render";
import { type Call, readerMayWrite, settleUntilQuiet, sweepKeys, sweepTimeLimit } from "../../test/keySweep";
import { App } from "../shell/App";
import { mail, mailRow, notificationRow, preferences } from "./testing";

// G2 on screen for the notifications screens and the bell, by keyboard: the whole app is shown to a user who may see their
// notifications and the sent e-mail and may change no setting; on each screen, with a record open and on the list alone, every
// key a keyboard has is pressed alone and with every modifier and every control the keyboard reaches is activated: no request other
// than a read leaves, except marking one's own notifications as read (what opening one does). The control: a user who may change
// their settings finds the checkbox's write.

let view: Rendered | undefined;
let calls: Call[] = [];

beforeEach(() => localStorage.clear());
afterEach(() => closeView());

function closeView() {
  view?.unmount();
  view = undefined;
}

const reads = ["notifications.inbox.read", "notifications.preferences.read", "notifications.mail.inspect"];

const session = (permissions: string[]) => ({
  authenticated: true,
  user: { id: "u1", email: "viewer@alnoor.example", displayName: "Huda Viewer", language: "en" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م" },
  permissions,
  menu: [
    { key: "notifications.inbox", labelKey: "notifications.menu.inbox", path: "/notifications/inbox", group: "personal" },
    { key: "notifications.mail", labelKey: "notifications.menu.mail", path: "/notifications/mail", group: "settings" },
  ],
  expiresAt: null,
});

const column = (key: string, labelKey: string, type = "text") => ({
  key, labelKey, type, sortable: true, filterable: true, groupable: false, aggregate: false, hidden: false, choices: [], operators: ["eq", "contains"],
});
const definition = (key: string, endpoint: string, first: string, labelKey: string) => ({
  key, labelKey: `${key}.title`, endpoint, columns: [column(first, labelKey)], searchFields: [first], defaultSort: first, presets: [], canShare: false, maxTake: 200,
});

async function open(path: string, permissions: string[]): Promise<Call[]> {
  closeView();
  window.history.replaceState(null, "", path);
  const canChange = permissions.includes("notifications.preferences.update");
  calls = mockFetch((method, url) => {
    const p = new URL(url, "http://localhost").pathname;
    if (url === "/api/auth/session") return { status: 200, body: session(permissions) };
    if (method === "PUT" && canChange && p === "/api/notifications/preferences") return { status: 200, body: preferences() };
    if (method === "POST" && p.startsWith("/api/notifications/inbox/")) return { status: 200, body: { ...notificationRow(), isRead: true, count: 1 } };
    if (method !== "GET") return { status: 403, body: { code: "forbidden", title: "Not allowed." } };
    if (p === "/api/lists/notifications.inbox/definition") return { status: 200, body: definition("notifications.inbox", "/api/notifications/inbox", "titleEn", "notifications.column.title") };
    if (p === "/api/lists/notifications.mail/definition") return { status: 200, body: definition("notifications.mail", "/api/notifications/mail", "mailSubject", "notifications.mail.subject") };
    if (p.endsWith("/views")) return { status: 200, body: { items: [] } };
    if (p === "/api/notifications/inbox") return { status: 200, body: { items: [notificationRow()], total: 1, next: null } };
    if (p === "/api/notifications/inbox/unread-count") return { status: 200, body: { count: 1 } };
    if (p === "/api/notifications/preferences") return { status: 200, body: preferences() };
    if (p === "/api/notifications/mail") return { status: 200, body: { items: [mailRow()], total: 1, next: null } };
    if (p === "/api/notifications/mail/e1") return { status: 200, body: mail() };
    return { status: 404, body: {} };
  });
  view = await render(<App language="en" />);
  await settleUntilQuiet(() => calls, () => view?.container.querySelector("main h1, main h2, main [role=grid]") != null && (!path.includes("preferences") || view.container.querySelector("input[type=checkbox]") != null));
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

/** What anyone who sees their notifications may do: mark them read (opening a notification does, and so does the list's "mark all"). */
const ownState = (call: Call) => readerMayWrite(call) || (call.method === "POST" && /^\/api\/notifications\/inbox\/([\w-]+\/read|read-all)$/.test(new URL(call.url, "http://localhost").pathname));

async function sweep(path: string, permissions = reads, exhaustive = false, allowed = ownState) {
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
    allowed,
  });
}

describe("notifications screens by keyboard, for a user who may see them and change no setting", () => {
  for (const path of ["/notifications/inbox", "/notifications/mail?open=e1", "/notifications/mail", "/notifications/preferences"]) {
    it(`${path}: no key, and no control the keyboard reaches, sends anything but reads`, async () => {
      expect(await sweep(path)).toEqual([]);
    }, sweepTimeLimit);
  }

  it("the control: for a user who may change their settings the checkbox is live and its change writes (the sweep reaches buttons only, so it is pressed here)", async () => {
    await open("/notifications/preferences", [...reads, "notifications.preferences.update"]);
    const box = view!.container.querySelector<HTMLInputElement>('input[type=checkbox]:not([disabled])');
    expect(box).not.toBeNull();
    await act(async () => {
      box!.click();
    });
    await settleUntilQuiet(() => calls, () => calls.some((c) => c.method === "PUT"));
    expect(calls.some((c) => c.method === "PUT" && c.url === "/api/notifications/preferences")).toBe(true);
  }, sweepTimeLimit);

  it("for a user who may not change settings every checkbox is disabled", async () => {
    await open("/notifications/preferences", reads);
    const boxes = [...view!.container.querySelectorAll<HTMLInputElement>("input[type=checkbox]")];
    expect(boxes.length).toBeGreaterThan(0);
    expect(boxes.every((b) => b.disabled)).toBe(true);
  });
});
