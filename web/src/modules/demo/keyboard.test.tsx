import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { mockFetch, render, type Rendered } from "../../test/render";
import { type Call, settleUntilQuiet, sweepKeys, sweepTimeLimit } from "../../test/keySweep";
import { App } from "../shell/App";

// G2 on screen for the team notes screen, by keyboard: shown to a user who may only read, every key
// alone and with every modifier sends nothing but reads, and offers no form to write a note. The
// control: a user who may write finds the note form's save key.

let view: Rendered | undefined;
let calls: Call[] = [];

beforeEach(() => localStorage.clear());
afterEach(() => {
  view?.unmount();
  view = undefined;
});

const session = (permissions: string[]) => ({
  authenticated: true,
  user: { id: "u1", email: "viewer@alnoor.example", displayName: "Huda Viewer", language: "en" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م" },
  permissions,
  menu: [{ key: "demo.notes", labelKey: "demo.menu.notes", path: "/demo/notes", group: null }],
  expiresAt: null,
});

async function open(permissions: string[]): Promise<Call[]> {
  view?.unmount();
  window.history.replaceState(null, "", "/demo/notes");
  const canWrite = permissions.includes("demo.notes.create");
  calls = mockFetch((method, url) => {
    if (url === "/api/auth/session") return { status: 200, body: session(permissions) };
    if (method === "POST" && canWrite && url === "/api/demo/notes") return { status: 201, body: { id: "n2", title: "x", body: "", createdAt: "2026-11-30T08:00:00Z" } };
    if (method !== "GET") return { status: 403, body: { code: "forbidden", title: "Not allowed." } };
    if (url === "/api/demo/notes") return { status: 200, body: { notes: [{ id: "n1", title: "Month-end", body: "Delivery notes are checked.", createdAt: "2026-11-30T08:00:00Z" }] } };
    return { status: 404, body: {} };
  });
  view = await render(<App language="en" />);
  await settleUntilQuiet(() => calls, () => view?.container.querySelector("main h1") != null);
  return calls;
}

async function sweep(permissions: string[], exhaustive = false) {
  await open(permissions);
  return sweepKeys({
    exhaustive,
    calls,
    shown: () => window.location.pathname === "/demo/notes" && view?.container.querySelector("main") !== null,
    reopen: () => open(permissions),
    targets: [() => view!.container.querySelector<HTMLElement>("main h1") ?? null, () => view!.container.querySelector<HTMLElement>("main table") ?? null],
    // The note form is what a writer is offered; for a reader it must never be shown. (The sweep types no text, so the
    // save itself is refused by the screen's own validation before it sends anything: the offered form is the write.)
    forbidden: () => (view!.container.querySelector("main form") === null ? null : "a note form is offered"),
  });
}

describe("team notes by keyboard, for a user who may read and change nothing", () => {
  it("no key, and no control the keyboard reaches, sends anything but reads", async () => {
    expect(await sweep(["demo.notes.read"])).toEqual([]);
  }, sweepTimeLimit);

  it("the control: the same sweep for a user who may write finds the note form offered", async () => {
    const found = await sweep(["demo.notes.read", "demo.notes.create"], true);
    expect(found.some((w) => w.method === "OFFERED" && w.url === "a note form is offered")).toBe(true);
  }, sweepTimeLimit);
});
