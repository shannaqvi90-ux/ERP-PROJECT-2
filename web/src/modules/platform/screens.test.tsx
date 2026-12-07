import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { mockFetch, render, settle, type Rendered } from "../../test/render";
import { App } from "../shell/App";

let view: Rendered | undefined;

beforeEach(() => localStorage.clear());
afterEach(() => {
  view?.unmount();
  view = undefined;
});

const session = (language: "en" | "ar", permissions: string[]) => ({
  authenticated: true,
  user: { id: "u1", email: "admin@alnoor.example", displayName: "Mariam Al Mansoori", language, numerals: "latn" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م" },
  permissions,
  menu: [{ key: "platform.plan", labelKey: "platform.menu.plan", path: "/platform/plan", group: "settings" }],
  expiresAt: null,
});

const modules = {
  modules: [
    { name: "contacts", nameEn: "Contacts", nameAr: "جهات الاتصال", core: true, on: true, requires: [] },
    { name: "demo", nameEn: "Team notes", nameAr: "ملاحظات الفريق", core: false, on: false, requires: [] },
  ],
};
const plan = {
  planKey: "starter", nameEn: "Starter", nameAr: "الأساسية", state: "active", source: "operator", modules: [],
  limits: [{ limit: "users", max: 50, used: 12 }, { limit: "storage", max: 53687091200, used: 1073741824 }], licence: null, retentionUntil: null,
};

async function open(language: "en" | "ar", licence = false) {
  window.history.replaceState(null, "", "/platform/plan");
  mockFetch((_method, url) => {
    if (url === "/api/auth/session") return { status: 200, body: session(language, ["platform.plan.read", "platform.modules.read"]) };
    if (url === "/api/platform/modules") return { status: 200, body: modules };
    if (url === "/api/platform/plan") {
      return { status: 200, body: licence ? { ...plan, source: "licence", planKey: "licence", licence: { id: "LIC-1", holder: "alnoor", validUntil: "2026-12-01T00:00:00Z", graceDays: 5, expired: true, writesStopped: true } } : plan };
    }
    return { status: 404, body: {} };
  });
  view = await render(<App language={language} />);
  await settle();
  await settle();
}

const text = () => view!.container.querySelector("main")?.textContent ?? "";

describe("plan and modules screen", () => {
  it("shows which modules the workspace has and its use against each limit", async () => {
    await open("en");
    expect(text()).toContain("Plan and modules");
    expect(text()).toContain("Team notes");
    expect(text()).toContain("Off");
    expect(text()).toContain("Always on");
    expect(text()).toContain("Active users");
    expect(text()).toContain("12");
    expect(text()).toContain("50");
    // Storage in a unit that reads: 1 GB of 50 GB.
    expect(text()).toContain("1 GB");
    expect(text()).toContain("50 GB");
  });

  it("shows the screen in Arabic with the Arabic module names", async () => {
    await open("ar");
    expect(text()).toContain("الخطة والوحدات");
    expect(text()).toContain("ملاحظات الفريق");
    expect(text()).toContain("معطّلة");
  });

  it("says plainly when a licence has ended and writes are stopped", async () => {
    await open("en", true);
    expect(text()).toContain("LIC-1");
    expect(text()).toContain("nothing new can be saved");
  });
});
