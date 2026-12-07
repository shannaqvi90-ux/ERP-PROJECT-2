import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { I18nProvider } from "../../../kernel/i18n";
import { mockFetch, render, setInput, settle, submit, type Rendered } from "../../../test/render";
import { OperatorApp } from "./OperatorApp";

let view: Rendered | undefined;
const calls: { method: string; url: string; body: unknown }[] = [];

beforeEach(() => {
  localStorage.clear();
  calls.length = 0;
});
afterEach(() => {
  view?.unmount();
  view = undefined;
});

const operator = (permissions: string[], language: "en" | "ar" = "en") => ({ email: "operator@platform.example", displayName: "Platform operator", language, permissions });
const workspaces = {
  defaultRetentionDays: null,
  workspaces: [
    {
      code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م", state: "active", planKey: "full", planNameEn: "Full", planNameAr: "الكاملة", source: "operator",
      modules: ["demo"], limits: [{ limit: "users", max: null, used: 2004 }, { limit: "storage", max: null, used: 11181 }], closedAt: null, retentionUntil: null, deletionDue: false, licenceValidUntil: null,
    },
    {
      code: "gulfsteel", nameEn: "Gulf Steel Industries", nameAr: "صناعات الخليج للصلب", state: "closing", planKey: "starter", planNameEn: "Starter", planNameAr: "الأساسية", source: "operator",
      modules: [], limits: [{ limit: "users", max: 50, used: 12 }, { limit: "storage", max: 53687091200, used: 0 }], closedAt: "2026-12-01T00:00:00Z", retentionUntil: "2026-12-02T00:00:00Z", deletionDue: true, licenceValidUntil: null,
    },
  ],
};

async function open(signedIn: ReturnType<typeof operator> | null, language: "en" | "ar" = "en") {
  mockFetch((method, url, body) => {
    calls.push({ method, url, body });
    if (url === "/api/operator/session" && method === "GET") return signedIn ? { status: 200, body: signedIn } : { status: 401, body: { code: "operator.signInRequired", title: "Sign in" } };
    if (url === "/api/operator/session" && method === "POST") return { status: 401, body: { code: "operator.signIn.failed", title: "The e-mail address or password is wrong." } };
    if (url === "/api/operator/workspaces") return { status: 200, body: workspaces };
    return { status: 404, body: {} };
  });
  view = await render(
    <I18nProvider initial={language}>
      <OperatorApp />
    </I18nProvider>,
  );
  await settle();
  await settle();
}

const text = () => view!.container.textContent ?? "";

describe("platform operator console", () => {
  it("asks an operator to sign in with an operator account and shows the refusal", async () => {
    await open(null);
    expect(text()).toContain("Platform operator console");
    const [email, password] = Array.from(view!.container.querySelectorAll("input"));
    setInput(email as HTMLInputElement, "someone@platform.example");
    setInput(password as HTMLInputElement, "wrong-password");
    await submit(view!.container);
    await settle();
    expect(calls.some((c) => c.method === "POST" && c.url === "/api/operator/session")).toBe(true);
    expect(text()).toContain("The e-mail address or password is wrong.");
  });

  it("lists every workspace with its state, plan, modules and use against the plan, storage in a readable unit", async () => {
    await open(operator(["operator.console.read", "operator.console.manage"]));
    expect(text()).toContain("alnoor");
    expect(text()).toContain("gulfsteel");
    expect(text()).toContain("Full");
    expect(text()).toContain("11 KB of No limit");
    expect(text()).toContain("12 of 50");
    expect(text()).toContain("Retention ended: deletion due");
    expect(text()).toContain("New workspace");
  });

  it("offers no change to an operator who may only look", async () => {
    await open(operator(["operator.console.read"]));
    expect(text()).toContain("May look only");
    expect(text()).not.toContain("New workspace");
  });

  it("shows the console in Arabic", async () => {
    await open(operator(["operator.console.read"], "ar"), "ar");
    expect(text()).toContain("وحدة تحكم مشغّل المنصة");
    expect(text()).toContain("صناعات الخليج للصلب");
    expect(text()).toContain("انتهت مدة الاحتفاظ");
  });
});
