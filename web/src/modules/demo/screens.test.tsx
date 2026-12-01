import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { mockFetch, render, settle, type Rendered } from "../../test/render";
import { App } from "../shell/App";

let view: Rendered | undefined;

beforeEach(() => localStorage.clear());
afterEach(() => {
  view?.unmount();
  view = undefined;
});

const session = (permissions: string[]) => ({
  authenticated: true,
  user: { id: "u1", email: "admin@alnoor.example", displayName: "Mariam Al Mansoori", language: "en", numerals: "latn" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م" },
  permissions,
  menu: [{ key: "demo.notes", labelKey: "demo.menu.notes", path: "/demo/notes", group: null }],
  expiresAt: null,
});

async function open(permissions: string[]) {
  window.history.replaceState(null, "", "/demo/notes");
  mockFetch((_method, url) => {
    if (url === "/api/auth/session") return { status: 200, body: session(permissions) };
    if (url === "/api/demo/notes") return { status: 200, body: { notes: [{ id: "n1", title: "Month-end", body: "Delivery notes are checked.", createdAt: "2026-11-30T08:00:00Z" }] } };
    return { status: 404, body: {} };
  });
  view = await render(<App language="en" />);
  await settle();
  await settle();
}

const text = () => view!.container.querySelector("main")?.textContent ?? "";

describe("team notes screen", () => {
  it("lists the notes and offers writing one to whoever may", async () => {
    await open(["demo.notes.read", "demo.notes.create"]);
    expect(text()).toContain("Month-end");
    expect(view!.container.querySelector("main form")).not.toBeNull();
  });

  it("is read only for someone who may only read", async () => {
    await open(["demo.notes.read"]);
    expect(text()).toContain("Month-end");
    expect(view!.container.querySelector("main form")).toBeNull();
  });
});
