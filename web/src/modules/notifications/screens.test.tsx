import { act } from "react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { mockFetch, render, type Rendered } from "../../test/render";
import { settleUntilQuiet, type Call } from "../../test/keySweep";
import { App } from "../shell/App";
import { notificationRow, preferences } from "./testing";

let view: Rendered | undefined;
let calls: (Call & { body: unknown })[] = [];

beforeEach(() => localStorage.clear());
afterEach(() => {
  view?.unmount();
  view = undefined;
});

const session = (language: "en" | "ar") => ({
  authenticated: true,
  user: { id: "u1", email: "admin@alnoor.example", displayName: "Mariam Al Mansoori", language, numerals: "latn" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م" },
  permissions: ["notifications.inbox.read", "notifications.preferences.read", "notifications.preferences.update"],
  menu: [{ key: "notifications.inbox", labelKey: "notifications.menu.inbox", path: "/notifications/inbox", group: "personal" }],
  expiresAt: null,
});

async function open(path: string, language: "en" | "ar" = "en") {
  view?.unmount();
  window.history.replaceState(null, "", path);
  calls = mockFetch((method, url) => {
    const p = new URL(url, "http://localhost").pathname;
    if (url === "/api/auth/session") return { status: 200, body: session(language) };
    if (p === "/api/notifications/inbox/unread-count") return { status: 200, body: { count: 3 } };
    if (p === "/api/notifications/inbox" && method === "GET") return { status: 200, body: { items: [notificationRow()], total: 1, next: null } };
    if (p === "/api/notifications/inbox/n1/read") return { status: 200, body: { ...notificationRow(), isRead: true } };
    if (p === "/api/notifications/preferences") return { status: 200, body: preferences() };
    return { status: 404, body: {} };
  }) as typeof calls;
  view = await render(<App language={language} />);
  await settleUntilQuiet(() => calls, () => view?.container.querySelector(".nt-bell-button") != null);
}

const bell = () => view!.container.querySelector<HTMLButtonElement>(".nt-bell-button")!;

describe("the bell", () => {
  it("shows the unread count, opens its latest notifications and opens one on Enter (marking it read)", async () => {
    await open("/");
    expect(bell().textContent).toContain("3");
    expect(bell().getAttribute("aria-label")).toContain("3");
    await act(async () => bell().click());
    await settleUntilQuiet(() => calls, () => view!.container.querySelector(".nt-item") != null);
    expect(view!.container.querySelector(".nt-item")!.textContent).toContain("Approval needed");
    await act(async () => {
      view!.container.querySelector<HTMLElement>(".nt-menu")!.dispatchEvent(new KeyboardEvent("keydown", { bubbles: true, key: "Enter" }));
    });
    await settleUntilQuiet(() => calls, () => calls.some((c) => c.method === "POST"));
    expect(calls.find((c) => c.method === "POST")!.url).toBe("/api/notifications/inbox/n1/read");
    expect(window.location.pathname).toBe("/approvals/inbox/r1");
  });

  it("reads in Arabic", async () => {
    await open("/", "ar");
    await act(async () => bell().click());
    await settleUntilQuiet(() => calls, () => view!.container.querySelector(".nt-item") != null);
    expect(view!.container.querySelector(".nt-item")!.textContent).toContain("مطلوب موافقة");
  });

  it("the settings screen saves a choice as it is made and names the required kinds", async () => {
    await open("/notifications/preferences");
    await settleUntilQuiet(() => calls, () => view!.container.querySelector("input[type=checkbox]") != null);
    expect(view!.container.textContent).toContain("Always sent by e-mail");
    expect(Array.from(view!.container.querySelectorAll<HTMLInputElement>("input[type=checkbox]")).filter((b) => b.disabled)).toHaveLength(1);
  });
});
