import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { mockFetch, render, settle, type Rendered } from "../../test/render";
import { App } from "../shell/App";

let view: Rendered | undefined;

beforeEach(() => localStorage.clear());
afterEach(() => {
  view?.unmount();
  view = undefined;
});

const session = (permissions: string[], modulesOff?: string[], language: "en" | "ar" = "en") => ({
  authenticated: true,
  user: { id: "u1", email: "admin@alnoor.example", displayName: "Mariam Al Mansoori", language, numerals: "latn" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م" },
  permissions,
  menu: [{ key: "demo.notes", labelKey: "demo.menu.notes", path: "/demo/notes", group: null }],
  expiresAt: null,
  ...(modulesOff ? { modulesOff } : {}),
});

async function open(permissions: string[], modulesOff?: string[], language: "en" | "ar" = "en") {
  window.history.replaceState(null, "", "/demo/notes");
  mockFetch((_method, url) => {
    if (url === "/api/auth/session") return { status: 200, body: session(permissions, modulesOff, language) };
    if (url === "/api/demo/notes") return { status: 200, body: { notes: [{ id: "n1", title: "Month-end", body: "Delivery notes are checked.", createdAt: "2026-11-30T08:00:00Z" }] } };
    return { status: 404, body: {} };
  });
  view = await render(<App language={language} />);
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

  it("answers the screen's address as an unknown page in a workspace that has the module off, naming neither the module nor roles (critic p17 round 2)", async () => {
    for (const language of ["en", "ar"] as const) {
      await open([], ["demo"], language);
      const shown = text();
      expect(shown).toContain(language === "en" ? "Page not found" : "الصفحة غير موجودة");
      expect(shown).not.toContain(language === "en" ? "Team notes" : "ملاحظات الفريق");
      expect(view!.container.querySelector("main [role=alert]")).toBeNull();
      view!.unmount();
      view = undefined;
    }
  });

  it("still says no access to someone whose roles lack the screen in a workspace that has the module on", async () => {
    await open(["contacts.contacts.read"]);
    expect(view!.container.querySelector("main [role=alert]")).not.toBeNull();
  });
});
