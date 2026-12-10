import { act } from "react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { listReply } from "../../test/lists";
import { mockFetch, render, settle, setInput, submit, type Rendered } from "../../test/render";
import { App } from "../shell/App";
import { formKeys } from "./UserPanel";

let view: Rendered | undefined;

afterEach(() => view?.unmount());

beforeEach(() => {
  localStorage.clear();
});

const all = [
  "identity.profile.update",
  "identity.roles.create",
  "identity.roles.delete",
  "identity.roles.read",
  "identity.roles.update",
  "identity.signIns.read",
  "identity.users.create",
  "identity.users.delete",
  "identity.users.read",
  "identity.users.resetPassword",
  "identity.users.update",
];

const session = (permissions: string[], language = "en") => ({
  authenticated: true,
  user: { id: "me", email: "admin@demo-trading.example", displayName: "Mariam", language },
  tenant: { id: "t1", code: "demo", nameEn: "Demo Trading", nameAr: "ديمو" },
  permissions,
  menu: [
    { key: "identity.users", labelKey: "identity.menu.users", path: "/identity/users", group: "settings" },
    { key: "identity.roles", labelKey: "identity.menu.roles", path: "/identity/roles", group: "settings" },
  ],
  expiresAt: null,
});

const clerk = { id: "r-clerk", nameEn: "Contacts clerk", nameAr: "كاتب جهات الاتصال", permissions: ["identity.users.read"], isSystem: false, userCount: 0, version: 1 };
const admin = { id: "r-admin", nameEn: "Administrator", nameAr: "مدير النظام", permissions: all, isSystem: true, userCount: 1, version: 1 };
const catalogue = [
  { key: "identity.users.read", module: "identity", label: "View users", moduleLabel: "Users and access", resource: "users", action: "read", resourceLabel: "Users" },
  { key: "identity.users.create", module: "identity", label: "Create users", moduleLabel: "Users and access", resource: "users", action: "create", resourceLabel: "Users" },
  { key: "identity.users.resetPassword", module: "identity", label: "Reset passwords", moduleLabel: "Users and access", resource: "users", action: "resetPassword", resourceLabel: "Users" },
  { key: "identity.roles.read", module: "identity", label: "View roles", moduleLabel: "Users and access", resource: "roles", action: "read", resourceLabel: "Roles" },
  { key: "tenancy.tenant.read", module: "tenancy", label: "View the workspace", moduleLabel: "Workspace", resource: "tenant", action: "read", resourceLabel: "View the workspace" },
];

function key(target: EventTarget, init: KeyboardEventInit) {
  act(() => {
    target.dispatchEvent(new KeyboardEvent("keydown", { bubbles: true, cancelable: true, ...init }));
  });
}

describe("users screen", () => {
  it("creates an invited user from the keyboard: n, local part only, a role by filter, Ctrl+Enter, and shows the set-up code once", async () => {
    window.history.replaceState(null, "", "/identity/users");
    const calls = mockFetch((method, url, body) => {
      if (url === "/api/auth/session") return { status: 200, body: session(all) };
      const list = listReply(method, url);
      if (list) return list;
      if (url.startsWith("/api/identity/users?")) return { status: 200, body: { items: [], total: 0 } };
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk], total: 2 } };
      if (method === "POST" && url === "/api/identity/users") {
        const b = body as Record<string, unknown>;
        return { status: 201, body: { id: "u-new", ...b, isActive: true, lastSignInAt: null, createdAt: "2026-10-03T00:00:00Z", version: 1, pendingSetup: true, setupCode: "K7QM-3XRA-PZ9D", setupCodeExpiresAt: "2026-10-10T00:00:00Z" } };
      }
      if (url === "/api/identity/users/u-new")
        return { status: 200, body: { id: "u-new", email: "hessa.clerk@demo-trading.example", displayName: "Hessa Clerk", language: "en", isActive: true, roleIds: ["r-clerk"], lastSignInAt: null, createdAt: "2026-10-03T00:00:00Z", version: 1, pendingSetup: true } };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    await act(async () => new Promise((r) => setTimeout(r, 200)));

    key(document.body, { key: "n" });
    await settle();
    const email = view.container.querySelector<HTMLInputElement>('input[name="email"]')!;
    expect(document.activeElement).toBe(email);
    expect(view.container.textContent).toContain("@demo-trading.example");
    setInput(email, "hessa.clerk");
    act(() => email.dispatchEvent(new FocusEvent("blur")));
    act(() => email.dispatchEvent(new FocusEvent("focusout", { bubbles: true })));
    await settle();
    expect(view.container.querySelector<HTMLInputElement>('input[name="displayName"]')!.value).toBe("Hessa Clerk");

    // The Administrator role grants nothing more than the caller holds here, but filter picks the clerk.
    const filter = view.container.querySelector<HTMLInputElement>('input[aria-label="Find a role"]')!;
    setInput(filter, "clerk");
    key(filter, { key: "Enter" });
    await settle();
    key(filter, { key: "Enter", ctrlKey: true });
    await settle();
    await settle();

    const post = calls.find((c) => c.method === "POST" && c.url === "/api/identity/users")!;
    expect(post.body).toEqual({ email: "hessa.clerk@demo-trading.example", displayName: "Hessa Clerk", language: "en", roleIds: ["r-clerk"] });
    expect(view.container.querySelector('[data-testid="setup-code"]')!.textContent).toBe("K7QM-3XRA-PZ9D");
    expect(window.location.search).toBe("?open=u-new");
  });

  it("names in the Roles column the roles held in every company, those held in one company with its code, and roles elsewhere", async () => {
    // Critic p03 round 5: a user whose roles were all per company showed an empty Roles cell.
    window.history.replaceState(null, "", "/identity/users");
    const row = (id: string, displayName: string, extra: Record<string, unknown>) => ({
      id, email: `${id}@demo-trading.example`, displayName, language: "en", isActive: true, roleIds: [], lastSignInAt: null, createdAt: "2026-10-03T00:00:00Z", version: 1, ...extra,
    });
    const items = [
      row("u-mgr", "Dubai Manager", { companyRoles: [{ roleId: "r-admin", companyId: "c-dxb" }] }),
      row("u-acc", "Accountant", { roleIds: ["r-clerk"], companyRoles: [{ roleId: "r-admin", companyId: "c-fze" }], rolesElsewhere: true }),
    ];
    mockFetch((m, url) => {
      if (url === "/api/auth/session") return { status: 200, body: session(all) };
      const list = listReply(m, url);
      if (list) return list;
      if (url.startsWith("/api/identity/users?")) return { status: 200, body: { items, total: items.length } };
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk], total: 2 } };
      if (url === "/api/identity/companies")
        return { status: 200, body: [{ id: "c-dxb", code: "ALN-DXB", legalNameEn: "Al Noor Trading LLC", legalNameAr: "شركة النور" }, { id: "c-fze", code: "ALN-FZE", legalNameEn: "Al Noor FZE", legalNameAr: "النور" }] };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    await settle();
    const text = (name: string) => [...view!.container.querySelectorAll("tbody tr")].find((r) => r.textContent?.includes(name))!.textContent;
    expect(text("Dubai Manager")).toContain("Administrator (ALN-DXB)");
    expect(text("Accountant")).toContain("Contacts clerk, Administrator (ALN-FZE), roles in other companies");
  });

  // Critic p03 round 5: roles in one company and the starting company were only in the panel after
  // creation, and the starting company needed company access given first on another screen.
  for (const accessFails of [false, true]) {
    it(`creates a user with a role in one company, the companies they work in and where they start${accessFails ? ", and says so when the access is refused" : ""}`, async () => {
      window.history.replaceState(null, "", "/identity/users");
      const calls = mockFetch((method, url, body) => {
        if (url === "/api/auth/session") return { status: 200, body: session([...all, "tenancy.access.read", "tenancy.access.update"]) };
        const list = listReply(method, url);
        if (list) return list;
        if (url.startsWith("/api/identity/users?")) return { status: 200, body: { items: [], total: 0 } };
        if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk], total: 2 } };
        if (url === "/api/identity/companies")
          return { status: 200, body: [{ id: "c-dxb", code: "ALN-DXB", legalNameEn: "Al Noor Trading LLC", legalNameAr: "شركة النور" }, { id: "c-fze", code: "ALN-FZE", legalNameEn: "Al Noor FZE", legalNameAr: "النور" }] };
        if (method === "POST" && url === "/api/identity/users")
          return { status: 201, body: { id: "u-new", ...(body as object), isActive: true, lastSignInAt: null, createdAt: "2026-10-03T00:00:00Z", version: 1, pendingSetup: true, setupCode: "K7QM-3XRA-PZ9D" } };
        if (url === "/api/tenancy/access/u-new" && method === "GET") return { status: 200, body: { userId: "u-new", companies: [], options: [], version: 4 } };
        if (url === "/api/tenancy/access/u-new" && method === "PUT")
          return accessFails ? { status: 403, body: { title: "You may not give access to that company.", code: "tenancy.forbidden", status: 403 } } : { status: 200, body: {} };
        if (url === "/api/identity/users/u-new/default-company" && method === "GET") return { status: 200, body: { userId: "u-new", companyId: null, companies: [], version: 7 } };
        if (url === "/api/identity/users/u-new/default-company" && method === "PUT") return { status: 200, body: { userId: "u-new", companyId: "c-fze", companies: [], version: 8 } };
        if (url === "/api/identity/users/u-new")
          return { status: 200, body: { id: "u-new", email: "rana@demo-trading.example", displayName: "Rana", language: "en", isActive: true, roleIds: [], companyRoles: [{ roleId: "r-clerk", companyId: "c-fze" }], lastSignInAt: null, createdAt: "2026-10-03T00:00:00Z", version: 1, pendingSetup: true } };
        return { status: 404, body: {} };
      });
      view = await render(<App language="en" />);
      await settle();
      await act(async () => new Promise((r) => setTimeout(r, 200)));
      key(document.body, { key: "n" });
      await settle();
      setInput(view.container.querySelector<HTMLInputElement>('input[name="email"]')!, "rana");
      // A role in one company: the clerk role in ALN-FZE. Adding it ticks that company under "Works in".
      const company = view.container.querySelector<HTMLSelectElement>('select[name="companyRoleCompany"]')!;
      act(() => {
        company.value = "c-fze";
        company.dispatchEvent(new Event("change", { bubbles: true }));
      });
      const role = view.container.querySelector<HTMLSelectElement>('select[name="companyRoleRole"]')!;
      act(() => {
        role.value = "r-clerk";
        role.dispatchEvent(new Event("change", { bubbles: true }));
      });
      key(role, { key: "Enter" });
      await settle();
      const worksIn = [...view.container.querySelectorAll<HTMLInputElement>('input[name="worksIn"]')];
      expect(worksIn.map((c) => c.checked)).toEqual([false, true]);
      await act(async () => worksIn[0]!.click());
      const startsIn = view.container.querySelector<HTMLSelectElement>('select[name="defaultCompany"]')!;
      act(() => {
        startsIn.value = "c-fze";
        startsIn.dispatchEvent(new Event("change", { bubbles: true }));
      });
      key(startsIn, { key: "Enter", ctrlKey: true });
      await settle();
      await settle();

      const post = calls.find((c) => c.method === "POST" && c.url === "/api/identity/users")!;
      expect(post.body).toEqual({ email: "rana@demo-trading.example", displayName: "Rana", language: "en", roleIds: [], companyRoles: [{ companyId: "c-fze", roleId: "r-clerk" }] });
      const access = calls.find((c) => c.method === "PUT" && c.url === "/api/tenancy/access/u-new")!;
      expect(access.body).toEqual({ companies: [{ companyId: "c-fze", allBranches: true, branchIds: [] }, { companyId: "c-dxb", allBranches: true, branchIds: [] }], version: 4 });
      const starts = calls.find((c) => c.method === "PUT" && c.url === "/api/identity/users/u-new/default-company");
      expect(window.location.search).toBe("?open=u-new");
      expect(view.container.querySelector('[data-testid="setup-code"]')!.textContent).toBe("K7QM-3XRA-PZ9D");
      if (accessFails) {
        expect(starts).toBeUndefined();
        expect(view.container.textContent).toContain("The account was created, but its company access or starting company was not saved: You may not give access to that company.");
      } else {
        expect(starts!.body).toEqual({ companyId: "c-fze", version: 7 });
        expect(view.container.textContent).not.toContain("was not saved");
      }
    });
  }

  it("ticks the company the signed-in user works in for a new user until companies are chosen by hand (critic p03 round 7)", async () => {
    window.history.replaceState(null, "", "/identity/users");
    const calls = mockFetch((method, url, body) => {
      if (url === "/api/auth/session") return { status: 200, body: session([...all, "tenancy.access.read", "tenancy.access.update"]) };
      const list = listReply(method, url);
      if (list) return list;
      if (url.startsWith("/api/identity/users?")) return { status: 200, body: { items: [], total: 0 } };
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk], total: 2 } };
      if (url === "/api/identity/companies")
        return { status: 200, body: [{ id: "c-dxb", code: "ALN-DXB", legalNameEn: "Al Noor Trading LLC", legalNameAr: "شركة النور" }, { id: "c-fze", code: "ALN-FZE", legalNameEn: "Al Noor FZE", legalNameAr: "النور" }] };
      if (url === "/api/tenancy/workplace") return { status: 200, body: { companyId: "c-fze", branchId: null } };
      if (method === "POST" && url === "/api/identity/users")
        return { status: 201, body: { id: "u-new", ...(body as object), isActive: true, lastSignInAt: null, createdAt: "2026-10-03T00:00:00Z", version: 1, pendingSetup: true, setupCode: "K7QM-3XRA-PZ9D" } };
      if (url === "/api/tenancy/access/u-new" && method === "GET") return { status: 200, body: { userId: "u-new", companies: [], options: [], version: 4 } };
      if (url === "/api/tenancy/access/u-new" && method === "PUT") return { status: 200, body: {} };
      if (url === "/api/identity/users/u-new")
        return { status: 200, body: { id: "u-new", email: "rana@demo-trading.example", displayName: "Rana", language: "en", isActive: true, roleIds: ["r-clerk"], lastSignInAt: null, createdAt: "2026-10-03T00:00:00Z", version: 1, pendingSetup: true } };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    await act(async () => new Promise((r) => setTimeout(r, 200)));
    key(document.body, { key: "n" });
    await settle();
    const worksIn = () => [...view!.container.querySelectorAll<HTMLInputElement>('input[name="worksIn"]')].map((c) => c.checked);
    expect(worksIn()).toEqual([false, true]);
    setInput(view.container.querySelector<HTMLInputElement>('input[name="email"]')!, "rana");
    key(view.container.querySelector<HTMLInputElement>('input[name="email"]')!, { key: "Enter", ctrlKey: true });
    await settle();
    await settle();
    const access = calls.find((c) => c.method === "PUT" && c.url === "/api/tenancy/access/u-new")!;
    expect(access.body).toEqual({ companies: [{ companyId: "c-fze", allBranches: true, branchIds: [] }], version: 4 });
  });

  it("hides creation and account actions from a read-only user", async () => {
    window.history.replaceState(null, "", "/identity/users?open=u1");
    mockFetch((_m, url) => {
      if (url === "/api/auth/session") return { status: 200, body: session(["identity.users.read"]) };
      const list = listReply(_m, url);
      if (list) return list;
      if (url.startsWith("/api/identity/users?")) return { status: 200, body: { items: [], total: 0 } };
      if (url === "/api/identity/users/u1")
        return { status: 200, body: { id: "u1", email: "x@y.example", displayName: "Someone", language: "en", isActive: true, roleIds: [], lastSignInAt: null, createdAt: "2026-10-03T00:00:00Z", version: 1, pendingSetup: false } };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    await settle();
    expect(view.container.textContent).toContain("Someone");
    const buttons = [...view.container.querySelectorAll("button")].map((b) => b.textContent);
    expect(buttons).not.toContain("New user");
    expect(buttons).not.toContain("Save");
    expect(buttons).not.toContain("Reset password…");
    expect(buttons).not.toContain("Sign out everywhere");
    expect(buttons).not.toContain("Sign-in history");
  });
});

describe("users screen bulk actions", () => {
  const people = [
    { id: "me", email: "admin@demo-trading.example", displayName: "Mariam", language: "en", isActive: true, roleIds: ["r-admin"], lastSignInAt: null, createdAt: "2026-10-03T00:00:00Z", version: 3, pendingSetup: false },
    { id: "u2", email: "hessa@demo-trading.example", displayName: "Hessa", language: "ar", isActive: true, roleIds: ["r-clerk"], lastSignInAt: null, createdAt: "2026-10-02T00:00:00Z", version: 7, pendingSetup: false },
    { id: "u3", email: "omar@demo-trading.example", displayName: "Omar", language: "en", isActive: false, roleIds: [], lastSignInAt: null, createdAt: "2026-10-01T00:00:00Z", version: 2, pendingSetup: false },
  ];

  async function showUsers(
    permissions: string[],
    put: (url: string) => { status: number; body: unknown },
    more: { total?: number; address?: string; post?: (url: string, body: unknown) => { status: number; body: unknown }; language?: "en" | "ar" } = {},
  ) {
    window.history.replaceState(null, "", more.address ?? "/identity/users");
    const calls = mockFetch((method, url, body) => {
      if (url === "/api/auth/session") return { status: 200, body: session(permissions, more.language ?? "en") };
      const list = listReply(method, url);
      if (list) return list;
      if (method === "GET" && url.startsWith("/api/identity/users?"))
        return { status: 200, body: { items: people, total: more.total ?? people.length, next: more.total ? "cursor" : null, groups: null } };
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk], total: 2 } };
      if (method === "PUT") return put(url);
      if (method === "POST" && more.post) return more.post(url, body);
      return { status: 404, body: {} };
    });
    view = await render(<App language={more.language ?? "en"} />);
    await settle();
    await act(async () => new Promise((r) => setTimeout(r, 200)));
    return calls;
  }

  const grid = () => view!.container.querySelector<HTMLElement>('[role="grid"]')!;
  const barButton = (label: string) => [...view!.container.querySelectorAll<HTMLButtonElement>(".list-selectionbar button")].find((b) => b.textContent === label);
  // The app's own confirmation (never the browser's window.confirm, whose buttons follow the
  // browser's language and sit outside the keyboard and right-to-left layout).
  const dialog = () => view!.container.querySelector<HTMLElement>('[role="alertdialog"]');
  const dialogButton = (label: string) => [...(dialog()?.querySelectorAll<HTMLButtonElement>("button") ?? [])].find((b) => b.textContent === label);
  const realConfirm = window.confirm;
  beforeEach(() => {
    window.confirm = () => {
      throw new Error("window.confirm was called: the list asks in its own dialog");
    };
  });
  afterEach(() => {
    window.confirm = realConfirm;
  });

  it("deactivates the chosen users from the keyboard selection, skips those already inactive and reports what the API refused", async () => {
    const calls = await showUsers(all, (url) =>
      url.endsWith("/me")
        ? { status: 403, body: { type: "about:blank", title: "Forbidden", status: 403, code: "identity.cannotChangeOwnAccess" } }
        : { status: 200, body: { ...people[1], isActive: false, version: 8 } },
    );
    act(() => grid().focus());
    key(grid(), { key: "a", ctrlKey: true });
    await settle();
    expect(view!.container.textContent).toContain("3 selected");
    const deactivate = barButton("Deactivate")!;
    expect(deactivate).toBeTruthy();
    await act(async () => deactivate.click());
    await settle();
    // Asked first, for the chosen rows too, in the app's dialog with the confirming button focused
    // (Enter confirms); nothing is sent before the answer.
    expect(dialog()).toBeTruthy();
    expect(dialog()!.getAttribute("aria-modal")).toBe("true");
    expect(dialog()!.textContent).toContain("Deactivate the 3 chosen users? They will no longer be able to sign in.");
    expect(document.activeElement).toBe(dialogButton("Deactivate"));
    expect(calls.filter((c) => c.method === "PUT")).toEqual([]);
    await act(async () => dialogButton("Deactivate")!.click());
    await settle();
    await settle();
    expect(dialog()).toBeNull();

    const puts = calls.filter((c) => c.method === "PUT");
    expect(puts.map((c) => c.url).sort()).toEqual(["/api/identity/users/me", "/api/identity/users/u2"]);
    // The same change the user panel saves: name, language, roles and version kept, only the state changed.
    expect(puts.find((c) => c.url.endsWith("/u2"))!.body).toEqual({ displayName: "Hessa", language: "ar", isActive: false, roleIds: ["r-clerk"], version: 7 });
    expect(view!.container.textContent).toContain("1 user changed.");
    expect(view!.container.textContent).toContain("1 user was not changed");
    expect(view!.container.querySelector(".list-selectionbar")).toBeNull();
  });

  it("activates only inactive users", async () => {
    const calls = await showUsers(all, () => ({ status: 200, body: { ...people[2], isActive: true, version: 3 } }));
    act(() => grid().focus());
    key(grid(), { key: "a", ctrlKey: true });
    await settle();
    await act(async () => barButton("Activate")!.click());
    await settle();
    expect(dialog()!.textContent).toContain("Activate the 3 chosen users?");
    await act(async () => dialogButton("Activate")!.click());
    await settle();
    await settle();
    const puts = calls.filter((c) => c.method === "PUT");
    expect(puts.map((c) => c.url)).toEqual(["/api/identity/users/u3"]);
    expect(view!.container.textContent).toContain("1 user changed.");
    expect(view!.container.textContent).not.toContain("was not changed");
  });

  it("changes nothing and keeps the chosen rows when the confirmation is cancelled with Escape", async () => {
    const calls = await showUsers(all, () => ({ status: 200, body: { ...people[1], isActive: false, version: 8 } }));
    act(() => grid().focus());
    key(grid(), { key: "a", ctrlKey: true });
    await settle();
    // Pressed from the keyboard: the button has focus when it opens the dialog.
    act(() => barButton("Deactivate")!.focus());
    await act(async () => barButton("Deactivate")!.click());
    await settle();
    expect(dialog()).toBeTruthy();
    key(dialog()!, { key: "Escape" });
    await settle();
    expect(dialog()).toBeNull();
    expect(calls.filter((c) => c.method === "PUT")).toEqual([]);
    expect(view!.container.textContent).toContain("3 selected");
    // Focus goes back to the button that asked.
    expect(document.activeElement).toBe(barButton("Deactivate"));
  });

  it("asks in Arabic, right to left, with Arabic buttons, on an Arabic screen", async () => {
    await showUsers(all, () => ({ status: 200, body: {} }), { language: "ar" });
    act(() => grid().focus());
    key(grid(), { key: "a", ctrlKey: true });
    await settle();
    await act(async () => barButton("إلغاء التفعيل")!.click());
    await settle();
    expect(dialog()!.textContent).toContain("هل تريد إلغاء تفعيل 3 مستخدمين مختارين؟");
    expect(dialogButton("إلغاء التفعيل")).toBeTruthy();
    expect(dialogButton("إلغاء")).toBeTruthy();
    expect(dialog()!.closest("[dir]")?.getAttribute("dir") ?? document.documentElement.getAttribute("dir")).toBe("rtl");
  });

  describe("on all that match", () => {
    async function selectAllMatching(post: (url: string, body: unknown) => { status: number; body: unknown }, confirmed: boolean) {
      const asked: string[] = [];
      const answer = async () => {
        asked.push(dialog()?.querySelector("p")?.textContent ?? "(no dialog)");
        const button = confirmed ? dialog()!.querySelector<HTMLButtonElement>("button")! : dialogButton("Cancel")!;
        await act(async () => button.click());
        await settle();
      };
      const calls = await showUsers(all, () => ({ status: 500, body: {} }), { total: 3265, address: "/identity/users?q=pillai&filter=language%20eq%20'en'", post });
      act(() => grid().focus());
      key(grid(), { key: "a", ctrlKey: true });
      await settle();
      key(grid(), { key: "a", ctrlKey: true });
      await settle();
      expect(view!.container.textContent).toContain("All 3,265 matching rows selected");
      return { calls, asked, answer };
    }

    it("deactivates every matching user in one request with the list's search, filter and count, after a confirmation", async () => {
      const { calls, asked, answer } = await selectAllMatching(() => ({ status: 200, body: { matched: 3265, changed: 3200, unchanged: 63, refusedSelf: 1, refusedBeyondOwn: 1 } }), true);
      const deactivate = barButton("Deactivate")!;
      expect(deactivate.disabled).toBe(false);
      await act(async () => deactivate.click());
      await settle();
      expect(calls.filter((c) => c.method === "POST")).toEqual([]);
      await answer();
      await settle();
      expect(asked).toEqual(["Deactivate all 3,265 matching users? They will no longer be able to sign in."]);
      const posts = calls.filter((c) => c.method === "POST");
      expect(posts.map((c) => c.url)).toEqual(["/api/identity/users/matching/active"]);
      expect(posts[0]!.body).toEqual({ active: false, search: "pillai", filter: "language eq 'en'", expectedCount: 3265 });
      // Never one request per row.
      expect(calls.filter((c) => c.method === "PUT")).toEqual([]);
      expect(view!.container.textContent).toContain("3,200 users changed.");
      expect(view!.container.textContent).toContain("63 users needed no change.");
      expect(view!.container.textContent).toContain("2 users were not changed");
      expect(view!.container.querySelector(".list-selectionbar")).toBeNull();
    });

    it("changes nothing and keeps the selection when the confirmation is cancelled", async () => {
      const { calls, asked, answer } = await selectAllMatching(() => ({ status: 200, body: {} }), false);
      await act(async () => barButton("Activate")!.click());
      await settle();
      await answer();
      expect(asked).toEqual(["Activate all 3,265 matching users?"]);
      expect(calls.filter((c) => c.method === "POST" || c.method === "PUT")).toEqual([]);
      expect(view!.container.textContent).toContain("All 3,265 matching rows selected");
    });

    it("shows the API's reason when the matching rows changed meanwhile", async () => {
      const { answer } = await selectAllMatching(
        () => ({ status: 409, body: { type: "urn:erp:problem:list.matchingChanged", title: "The rows that match changed since you chose them (3265 then, 3266 now). Nothing was changed: look at the list again and retry.", status: 409, code: "list.matchingChanged" } }),
        true,
      );
      await act(async () => barButton("Deactivate")!.click());
      await settle();
      await answer();
      await settle();
      expect(view!.container.textContent).toContain("The rows that match changed since you chose them");
    });
  });

  it("offers no state change to a user who may not update users", async () => {
    await showUsers(["identity.users.read"], () => ({ status: 403, body: {} }));
    act(() => grid().focus());
    key(grid(), { key: "a", ctrlKey: true });
    await settle();
    expect(barButton("Copy")).toBeTruthy();
    expect(barButton("Deactivate")).toBeUndefined();
    expect(barButton("Activate")).toBeUndefined();
  });
});

describe("the shell's language switch on the users screen (critic p04 round 10)", () => {
  // The server's copy of the signed-in user's row: the switch changes its language and version.
  let mine: Record<string, unknown>;
  const others = [{ id: "u2", email: "hessa@demo-trading.example", displayName: "Hessa", language: "ar", isActive: true, roleIds: [], lastSignInAt: null, createdAt: "2026-10-02T00:00:00Z", version: 7, pendingSetup: false }];

  async function showOwnRecord() {
    mine = { id: "me", email: "admin@demo-trading.example", displayName: "Mariam", displayNameAr: "", language: "en", isActive: true, roleIds: ["r-admin"], lastSignInAt: null, createdAt: "2026-10-03T00:00:00Z", version: 3, pendingSetup: false };
    window.history.replaceState(null, "", "/identity/users?open=me");
    const calls = mockFetch((method, url, body) => {
      if (url === "/api/auth/session") return { status: 200, body: session(all, "en") };
      const list = listReply(method, url);
      if (list) return list;
      if (method === "GET" && url.startsWith("/api/identity/users?")) return { status: 200, body: { items: [mine, ...others], total: 2, next: null, groups: null } };
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk], total: 2 } };
      if (method === "PUT" && url === "/api/identity/me/preferences") {
        mine = { ...mine, ...(body as object), version: (mine.version as number) + 1 };
        return { status: 200, body: {} };
      }
      if (method === "GET" && url === "/api/identity/users/me") return { status: 200, body: mine };
      if (method === "PUT" && url === "/api/identity/users/me") {
        const sent = body as { version: number };
        if (sent.version !== mine.version) return { status: 409, body: { code: "concurrency", title: "Changed by someone else." } };
        mine = { ...mine, ...(body as object), version: (mine.version as number) + 1 };
        return { status: 200, body: mine };
      }
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    await act(async () => new Promise((r) => setTimeout(r, 200)));
    return calls;
  }

  const ownRow = () => [...view!.container.querySelectorAll<HTMLElement>(".list-row")].find((r) => r.textContent?.includes("admin@demo-trading.example"))!;
  const languageField = () => view!.container.querySelector<HTMLSelectElement>('[data-field="language"] select')!;

  it("Alt+L shows the new language in the user's own row and open record at once, and the record's next save is not refused", async () => {
    const calls = await showOwnRecord();
    expect(ownRow().textContent).toContain("English");
    expect(languageField().value).toBe("en");
    const listReads = () => calls.filter((c) => c.method === "GET" && c.url.startsWith("/api/identity/users?")).length;
    const readsBefore = listReads();

    key(document.body, { code: "KeyL", key: "l", altKey: true });
    await settle();
    await act(async () => new Promise((r) => setTimeout(r, 100)));
    await settle();
    expect(document.documentElement.lang).toBe("ar");
    expect(calls.some((c) => c.method === "PUT" && c.url === "/api/identity/me/preferences")).toBe(true);
    // The list read its rows again: the own row's Language now says Arabic, in Arabic.
    expect(listReads()).toBeGreaterThan(readsBefore);
    expect(ownRow().textContent).toContain("العربية");
    expect(ownRow().textContent).not.toContain("الإنجليزية");
    // The open record shows it too, as no change of the user's own.
    expect(languageField().value).toBe("ar");
    expect(view!.container.textContent).not.toContain("تغييرات غير محفوظة");

    // Editing the record and saving it sends the row's new version: no "changed by someone else".
    setInput(view!.container.querySelector<HTMLInputElement>('[data-field="displayNameAr"] input')!, "مريم");
    key(document.activeElement ?? document.body, { ctrlKey: true, key: "s", code: "KeyS" });
    await settle();
    await settle();
    const save = calls.filter((c) => c.method === "PUT" && c.url === "/api/identity/users/me");
    expect(save).toHaveLength(1);
    expect(save[0]!.body).toMatchObject({ version: 4, language: "ar", displayNameAr: "مريم" });
    expect(mine.displayNameAr).toBe("مريم");
  });

  it("keeps a Language the user is changing in the open record when the switch comes in, and saves it with the row's new version", async () => {
    const calls = await showOwnRecord();
    const field = languageField();
    act(() => {
      field.value = "ar";
      field.dispatchEvent(new Event("change", { bubbles: true }));
    });
    await settle();
    // The digits switch from the palette changes the same row (its version) but not its language.
    await act(async () => {
      const { savePreferences } = await import("../../kernel/preferences");
      await savePreferences("me", { numerals: "arab" });
    });
    await settle();
    await settle();
    expect(languageField().value).toBe("ar");
    expect(view!.container.textContent).toContain("Unsaved changes");
    key(languageField(), { ctrlKey: true, key: "s", code: "KeyS" });
    await settle();
    await settle();
    const save = calls.filter((c) => c.method === "PUT" && c.url === "/api/identity/users/me");
    expect(save).toHaveLength(1);
    expect(save[0]!.body).toMatchObject({ version: 4, language: "ar" });
    expect(mine).toMatchObject({ language: "ar", numerals: "arab" });
  });
});

describe("roles screen", () => {
  it("edits a role's permissions with search and bulk toggles, and never offers a permission the caller lacks", async () => {
    window.history.replaceState(null, "", "/identity/roles");
    const mine = all.filter((p) => p !== "identity.users.resetPassword");
    const calls = mockFetch((method, url, body) => {
      if (url === "/api/auth/session") return { status: 200, body: session(mine) };
      const list = listReply(method, url);
      if (list) return list;
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk], total: 2 } };
      if (url === "/api/identity/permissions") return { status: 200, body: catalogue };
      if (method === "PUT") return { status: 200, body: { ...clerk, ...(body as object) } };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    await settle();
    const row = [...view.container.querySelectorAll("tbody tr")].find((r) => r.textContent?.includes("Contacts clerk")) as HTMLElement;
    await act(async () => row.click());
    await settle();

    const reset = view.container.querySelector<HTMLInputElement>('input[aria-label="Reset passwords"]')!;
    expect(reset.disabled).toBe(true);
    // Search narrows to the roles row; the module's bulk toggle then ticks what is shown and allowed.
    setInput(view.container.querySelector<HTMLInputElement>('input[aria-label="Search permissions"]')!, "roles");
    await settle();
    expect(view.container.querySelector('input[aria-label="View users"]')).toBeNull();
    const selectShown = [...view.container.querySelectorAll("button")].find((b) => b.textContent === "Select all shown")!;
    await act(async () => selectShown.click());
    setInput(view.container.querySelector<HTMLInputElement>('input[aria-label="Search permissions"]')!, "");
    await settle();
    expect(view.container.querySelector<HTMLInputElement>('input[aria-label="View roles"]')!.checked).toBe(true);
    expect(view.container.querySelector<HTMLInputElement>('input[aria-label="View the workspace"]')!.checked).toBe(false);

    await submit(view.container.querySelector("aside")!);
    await settle();
    const put = calls.find((c) => c.method === "PUT")!;
    expect(put.url).toBe("/api/identity/roles/r-clerk");
    expect(put.body).toEqual({ nameEn: "Contacts clerk", nameAr: "كاتب جهات الاتصال", permissions: ["identity.roles.read", "identity.users.read"], version: 1 });
  });

  it("ticks only the permissions a search matches: 'view' then Select all shown gives a view-only role", async () => {
    // Critic p03 round 5: the search kept whole rows, so "view" then "Select all shown" built a
    // near-administrator (deleting users, resetting passwords, changing the workspace).
    window.history.replaceState(null, "", "/identity/roles");
    const calls = mockFetch((method, url, body) => {
      if (url === "/api/auth/session") return { status: 200, body: session([...all, "tenancy.tenant.read"]) };
      const list = listReply(method, url);
      if (list) return list;
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk], total: 2 } };
      if (url === "/api/identity/permissions") return { status: 200, body: catalogue };
      if (method === "PUT") return { status: 200, body: { ...clerk, ...(body as object) } };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    await settle();
    const row = [...view.container.querySelectorAll("tbody tr")].find((r) => r.textContent?.includes("Contacts clerk")) as HTMLElement;
    await act(async () => row.click());
    await settle();
    setInput(view.container.querySelector<HTMLInputElement>('input[aria-label="Search permissions"]')!, "view");
    await settle();
    expect(view.container.querySelector('input[aria-label="Reset passwords"]')).toBeNull();
    expect(view.container.querySelector('input[aria-label="Create users"]')).toBeNull();
    const selectShown = [...view.container.querySelectorAll("button")].find((b) => b.textContent === "Select all shown")!;
    await act(async () => selectShown.click());
    setInput(view.container.querySelector<HTMLInputElement>('input[aria-label="Search permissions"]')!, "");
    await settle();
    for (const ticked of ["View users", "View roles", "View the workspace"]) expect(view.container.querySelector<HTMLInputElement>(`input[aria-label="${ticked}"]`)!.checked).toBe(true);
    for (const clear of ["Create users", "Reset passwords"]) expect(view.container.querySelector<HTMLInputElement>(`input[aria-label="${clear}"]`)!.checked).toBe(false);
    await submit(view.container.querySelector("aside")!);
    await settle();
    const put = calls.find((c) => c.method === "PUT")!;
    expect((put.body as { permissions: string[] }).permissions).toEqual(["identity.roles.read", "identity.users.read", "tenancy.tenant.read"]);
  });

  it("shows the Administrator system role read-only, with copy offered", async () => {
    window.history.replaceState(null, "", "/identity/roles");
    mockFetch((_m, url) => {
      if (url === "/api/auth/session") return { status: 200, body: session(all, "ar") };
      const list = listReply(_m, url);
      if (list) return list;
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk], total: 2 } };
      if (url === "/api/identity/permissions") return { status: 200, body: catalogue };
      return { status: 404, body: {} };
    });
    view = await render(<App language="ar" />);
    await settle();
    await settle();
    const row = [...view.container.querySelectorAll("tbody tr")].find((r) => r.textContent?.includes("مدير النظام")) as HTMLElement;
    await act(async () => row.click());
    await settle();
    const buttons = [...view.container.querySelectorAll("aside button")].map((b) => b.textContent);
    expect(buttons).toContain("نسخ الدور");
    expect(buttons).not.toContain("حفظ");
    expect(buttons).not.toContain("حذف الدور");
    expect(view.container.querySelector<HTMLInputElement>('aside input[name="nameEn"]')!.disabled).toBe(true);

    // A copy is named in each language in that language, on an Arabic screen too (critic p03
    // round 10: the Arabic name was "X (2)" while the English one said "X (copy)").
    const copy = [...view.container.querySelectorAll<HTMLButtonElement>("aside button")].find((b) => b.textContent === "نسخ الدور")!;
    await act(async () => copy.click());
    await settle();
    expect(view.container.querySelector<HTMLInputElement>('aside input[name="nameEn"]')!.value).toBe("Administrator (copy)");
    expect(view.container.querySelector<HTMLInputElement>('aside input[name="nameAr"]')!.value).toBe("مدير النظام (نسخة)");
  });

  it("names a copy in English and in Arabic, each in its own language, on an English screen", async () => {
    await openRole(all);
    const copy = [...view!.container.querySelectorAll<HTMLButtonElement>("aside button")].find((b) => b.textContent === "Copy role")!;
    await act(async () => copy.click());
    await settle();
    expect(view!.container.querySelector<HTMLInputElement>('aside input[name="nameEn"]')!.value).toBe("Contacts clerk (copy)");
    expect(view!.container.querySelector<HTMLInputElement>('aside input[name="nameAr"]')!.value).toBe("كاتب جهات الاتصال (نسخة)");
  });
});

describe("roles screen, per company and from the keyboard", () => {
  it("a role whose grants the user holds only through a role in the working company is shown read-only (critic p03 round 7)", async () => {
    window.history.replaceState(null, "", "/identity/roles");
    mockFetch((m, url) => {
      // Everything in the working company; in every company, only reading roles and users.
      if (url === "/api/auth/session") return { status: 200, body: { ...session(all), workspacePermissions: ["identity.roles.read", "identity.users.read"] } };
      const list = listReply(m, url);
      if (list) return list;
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk, desk], total: 3 } };
      if (url === "/api/identity/permissions") return { status: 200, body: catalogue };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    await settle();
    const row = [...view.container.querySelectorAll("tbody tr")].find((r) => r.textContent?.includes(desk.nameEn)) as HTMLElement;
    await act(async () => row.click());
    await settle();
    const buttons = [...view.container.querySelectorAll("aside button")].map((b) => b.textContent);
    expect(buttons).not.toContain("Save");
    expect(buttons).not.toContain("Copy role");
    expect(buttons).not.toContain("Delete role");
    expect(view.container.querySelector<HTMLInputElement>('aside input[name="nameEn"]')!.disabled).toBe(true);
  });

  it("Delete role moves the focus to the question; Escape keeps the role and gives the focus back to Delete role", async () => {
    await openRole(all);
    const remove = [...view!.container.querySelectorAll<HTMLButtonElement>("aside button")].find((b) => b.textContent === "Delete role")!;
    await act(async () => remove.click());
    await settle();
    const focused = document.activeElement as HTMLElement;
    expect(focused.tagName).toBe("BUTTON");
    expect(focused.closest('[role="alert"]')).not.toBeNull();
    key(focused, { key: "Escape", code: "Escape" });
    await settle();
    expect(view!.container.querySelector("aside")).not.toBeNull();
    expect(view!.container.querySelector('.id-confirm')).toBeNull();
    expect((document.activeElement as HTMLElement).textContent).toBe("Delete role");
  });
});

const desk = { id: "r-desk", nameEn: "Password desk", nameAr: "مكتب كلمات المرور", permissions: ["identity.users.read", "identity.users.resetPassword"], isSystem: false, userCount: 0, version: 1 };

// G2 on screen: for every action of the roles and users screens, a user holding everything but
// that action's permission does not see that action, and still sees the others. The server
// refuses all of them anyway; this keeps the screens from offering what will be refused.
async function openRole(permissions: string[], role = clerk) {
  window.history.replaceState(null, "", "/identity/roles");
  mockFetch((m, url) => {
    if (url === "/api/auth/session") return { status: 200, body: session(permissions) };
    const list = listReply(m, url);
    if (list) return list;
    // The role opened is listed once, whether it is the clerk or another role.
    const items = [admin, clerk, role].filter((r, i, all) => all.findIndex((x) => x.id === r.id) === i);
    if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items, total: items.length } };
    if (url === "/api/identity/permissions") return { status: 200, body: catalogue };
    return { status: 404, body: {} };
  });
  view = await render(<App language="en" />);
  await settle();
  await settle();
  const row = [...view.container.querySelectorAll("tbody tr")].find((r) => r.textContent?.includes(role.nameEn)) as HTMLElement;
  await act(async () => row.click());
  await settle();
  return [...view.container.querySelectorAll("aside button")].map((b) => b.textContent);
}

describe("screens hide exactly what a missing permission refuses", () => {
  const roleCases: [string, string][] = [
    ["identity.roles.delete", "Delete role"],
    ["identity.roles.update", "Save"],
    ["identity.roles.create", "Copy role"],
  ];
  for (const [permission, button] of roleCases) {
    it(`roles: without ${permission} there is no "${button}", and the other role actions remain`, async () => {
      const buttons = await openRole(all.filter((x) => x !== permission));
      expect(buttons).not.toContain(button);
      for (const [other, otherButton] of roleCases) if (other !== permission) expect(buttons).toContain(otherButton);
      view?.unmount();
      view = undefined;
      expect(await openRole(all)).toContain(button);
    });
  }

  it("roles: a role granting a permission the user lacks is shown read-only, with no copy or delete", async () => {
    const strong = { ...clerk, id: "r-strong", nameEn: "Password desk", nameAr: "مكتب كلمات المرور", permissions: ["identity.users.read", "identity.users.resetPassword"] };
    const buttons = await openRole(all.filter((x) => x !== "identity.users.resetPassword"), strong);
    expect(buttons).not.toContain("Save");
    expect(buttons).not.toContain("Copy role");
    expect(buttons).not.toContain("Delete role");
    expect(view!.container.textContent).toContain("only someone who holds all of them can change, copy or delete it");
    expect(view!.container.querySelector<HTMLInputElement>('aside input[name="nameEn"]')!.disabled).toBe(true);
  });

  async function openUser(permissions: string[], target: Record<string, unknown>, roles: Record<string, unknown>[] = [admin, clerk]) {
    window.history.replaceState(null, "", `/identity/users?open=${target.id as string}`);
    mockFetch((m, url) => {
      if (url === "/api/auth/session") return { status: 200, body: session(permissions) };
      const list = listReply(m, url);
      if (list) return list;
      if (url.startsWith("/api/identity/users?")) return { status: 200, body: { items: [], total: 0 } };
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: roles, total: roles.length } };
      if (url === `/api/identity/users/${target.id as string}`) return { status: 200, body: target };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    await settle();
    return [...view.container.querySelectorAll("aside button")].map((b) => b.textContent);
  }

  const invited = { id: "u-inv", email: "hesa.clerk@demo-trading.example", displayName: "Hesa Clerk", language: "en", isActive: true, roleIds: ["r-clerk"], lastSignInAt: null, createdAt: "2026-10-03T00:00:00Z", version: 1, pendingSetup: true };
  const userCases: [string, string][] = [
    ["identity.users.update", "Save"],
    ["identity.users.update", "Sign out everywhere"],
    ["identity.users.resetPassword", "Reset password…"],
    ["identity.users.delete", "Delete user"],
    ["identity.signIns.read", "Sign-in history"],
  ];
  for (const [permission, button] of userCases) {
    it(`users: without ${permission} there is no "${button}"`, async () => {
      const buttons = await openUser(all.filter((x) => x !== permission), invited);
      expect(buttons).not.toContain(button);
      for (const [other, otherButton] of userCases) if (other !== permission) expect(buttons).toContain(otherButton);
    });
  }

  it("users: nothing acts on someone whose roles grant more than the user holds, and nobody who signed in can be deleted", async () => {
    const stronger = { ...invited, id: "u-admin", displayName: "Mariam", roleIds: ["r-admin"], pendingSetup: false };
    let buttons = await openUser(all.filter((x) => x !== "identity.users.resetPassword"), stronger);
    for (const hidden of ["Save", "Reset password…", "Sign out everywhere", "Delete user"]) expect(buttons).not.toContain(hidden);
    expect(view!.container.textContent).toContain("only someone who holds all of them can change their account");
    view?.unmount();
    view = undefined;
    buttons = await openUser(all, { ...invited, lastSignInAt: "2026-10-02T08:00:00Z", pendingSetup: false });
    expect(buttons).not.toContain("Delete user");
    expect(buttons).toContain("Reset password…");
  });
  // Critic p02 round 8 (routed): someone who also works in a company the signed-in user does not
  // work in is beyond them, which the screen cannot see from the roles; the server says so when the
  // user is read alone, and the panel offers nothing then, with the reason.
  it("users: nothing acts on someone the server refuses for the signed-in user (they also work elsewhere), and the panel says why", async () => {
    const elsewhere = { ...invited, id: "u-else", displayName: "Works Elsewhere", roleIds: ["r-clerk"], pendingSetup: false, refused: "identity.userWorksBeyondOwnCompanies" };
    let buttons = await openUser(all, elsewhere);
    for (const hidden of ["Save", "Reset password…", "Sign out everywhere", "Delete user"]) expect(buttons).not.toContain(hidden);
    expect(view!.container.textContent).toContain("companies you do not work in");
    view?.unmount();
    view = undefined;
    // Control: the same person without the refusal is the signed-in user's to change.
    buttons = await openUser(all, { ...elsewhere, refused: undefined });
    for (const shown of ["Save", "Reset password…", "Sign out everywhere"]) expect(buttons).toContain(shown);
  });

  // Critic p03 round 5: a clerk who may not read roles opened the Administrator and was offered
  // editable fields, Save and "Sign out everywhere"; the server refused both. Roles the screen
  // cannot read count as beyond the user.
  it("users: a user who may not read roles gets someone holding roles read-only, and someone holding none editable", async () => {
    const clerkOnly = ["identity.users.read", "identity.users.update"];
    const administrator = { ...invited, id: "u-admin", displayName: "Mariam", roleIds: ["r-admin"], pendingSetup: false };
    const manager = { ...invited, id: "u-mgr", displayName: "Dubai Manager", roleIds: [], companyRoles: [{ roleId: "r-admin", companyId: "c-dxb" }], pendingSetup: false };
    for (const target of [administrator, manager]) {
      const buttons = await openUser(clerkOnly, target, []);
      for (const hidden of ["Save", "Sign out everywhere"]) expect(buttons).not.toContain(hidden);
      // The files panel (p11) answers the kind's own update permission, which this clerk holds: its picker is the only extra input.
      expect([...view!.container.querySelectorAll("aside input:not([type=checkbox]):not([type=file]):not([disabled]):not([readonly])")].length).toBe(0);
      view?.unmount();
      view = undefined;
    }
    // Control: someone holding no role is the clerk's to change.
    const buttons = await openUser(clerkOnly, { ...invited, id: "u-plain", roleIds: [], pendingSetup: false }, []);
    for (const shown of ["Save", "Sign out everywhere"]) expect(buttons).toContain(shown);
  });

  // Critic p03 round 3, plant U2: the screens compared only identity permissions, so someone
  // holding every identity permission was offered Save, Reset password and Delete on a workspace
  // manager whose role grants only tenancy permissions. Every permission of another module (and
  // of a module of a later wave) alone, and on top of what the user holds, makes the record read-only.
  const elsewhere = ["tenancy.tenant.read", "tenancy.tenant.update", "tenancy.access.update", "lists.views.share", "ledger.entries.post"];
  for (const permission of elsewhere) {
    it(`users: someone whose role grants ${permission} is read-only to a user holding every identity permission`, async () => {
      for (const grants of [[permission], ["identity.users.read", permission]]) {
        const role = { ...clerk, id: "r-elsewhere", nameEn: "Workspace manager", permissions: grants };
        const buttons = await openUser(all, { ...invited, id: "u-manager", displayName: "Manager", roleIds: ["r-elsewhere"] }, [admin, clerk, role]);
        for (const hidden of ["Save", "Reset password…", "Sign out everywhere", "Delete user"]) expect(buttons).not.toContain(hidden);
        expect(view!.container.textContent).toContain("only someone who holds all of them can change their account");
        view?.unmount();
        view = undefined;
      }
      // Control: holding that permission too, the same account is editable.
      const role = { ...clerk, id: "r-elsewhere", nameEn: "Workspace manager", permissions: [permission] };
      const buttons = await openUser([...all, permission], { ...invited, id: "u-manager", displayName: "Manager", roleIds: ["r-elsewhere"] }, [admin, clerk, role]);
      for (const shown of ["Save", "Reset password…", "Sign out everywhere", "Delete user"]) expect(buttons).toContain(shown);
    });

    it(`roles: a role granting ${permission} is read-only to a user holding every identity permission`, async () => {
      for (const grants of [[permission], ["identity.users.read", permission]]) {
        const buttons = await openRole(all, { ...clerk, id: "r-elsewhere", nameEn: "Workspace manager", permissions: grants });
        for (const hidden of ["Save", "Copy role", "Delete role"]) expect(buttons).not.toContain(hidden);
        expect(view!.container.textContent).toContain("only someone who holds all of them can change, copy or delete it");
        view?.unmount();
        view = undefined;
      }
      const buttons = await openRole([...all, permission], { ...clerk, id: "r-elsewhere", nameEn: "Workspace manager", permissions: [permission] });
      for (const shown of ["Save", "Copy role", "Delete role"]) expect(buttons).toContain(shown);
    });
  }
});

// G2 on screen, the list toolbars (critic p03 round 2, plant U1: New role shown without
// identity.roles.create). Every button outside the open record, for every identity permission
// taken away in turn: exactly the toolbar actions that need that permission disappear, nothing
// else does, and the new-record keys (n, Alt+N) open nothing.
async function openList(screen: "users" | "roles", permissions: string[]) {
  window.history.replaceState(null, "", `/identity/${screen}`);
  mockFetch((m, url) => {
    if (url === "/api/auth/session") return { status: 200, body: session(permissions) };
    const list = listReply(m, url);
    if (list) return list;
    if (url.startsWith("/api/identity/users?")) return { status: 200, body: { items: [], total: 0 } };
    if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk], total: 2 } };
    if (url === "/api/identity/permissions") return { status: 200, body: catalogue };
    return { status: 404, body: {} };
  });
  view = await render(<App language="en" />);
  await settle();
  await settle();
  const screenEl = view.container.querySelector(".id-screen");
  // Without the screen's read permission the screen itself is not offered.
  if (!screenEl) return [];
  return [...screenEl.querySelectorAll("button")].filter((b) => !b.closest("aside")).map((b) => b.textContent ?? "").sort();
}

const newRecordForm = () => view!.container.querySelector('aside input[name="email"], aside input[name="nameEn"]');

describe("list toolbars offer exactly what the user may do", () => {
  const toolbarActions: Record<"users" | "roles", Record<string, string>> = {
    users: { "New user": "identity.users.create" },
    roles: { "New role": "identity.roles.create" },
  };
  for (const screen of ["users", "roles"] as const) {
    for (const permission of all) {
      it(`${screen}: without ${permission}, exactly the toolbar actions needing it are gone`, async () => {
        const full = await openList(screen, all);
        for (const action of Object.keys(toolbarActions[screen])) expect(full).toContain(action);
        view?.unmount();
        view = undefined;
        const without = await openList(screen, all.filter((x) => x !== permission));
        const screenRead = screen === "users" ? "identity.users.read" : "identity.roles.read";
        const expected = permission === screenRead ? [] : full.filter((b) => toolbarActions[screen][b] !== permission);
        expect(without).toEqual(expected);
        if (Object.values(toolbarActions[screen]).includes(permission) || permission === screenRead) {
          key(document.body, { key: "n" });
          await settle();
          key(document.body, { key: "n", code: "KeyN", altKey: true });
          await settle();
          expect(newRecordForm()).toBeNull();
        }
      });
    }
  }

  it("roles: a read-only user sees no New role, and n or Alt+N opens nothing", async () => {
    const buttons = await openList("roles", ["identity.roles.read"]);
    expect(buttons).not.toContain("New role");
    key(document.body, { key: "n" });
    key(document.body, { key: "n", code: "KeyN", altKey: true });
    await settle();
    expect(newRecordForm()).toBeNull();
  });

  for (const screen of ["users", "roles"] as const) {
    it(`${screen}: Alt+N starts a new record while the search box the list focuses on arrival has the focus`, async () => {
      await openList(screen, all);
      const search = view!.container.querySelector<HTMLInputElement>(".list-search input")!;
      act(() => search.focus());
      // A plain n is typed into the search (the shortcut stays out of fields)…
      key(search, { key: "n", code: "KeyN" });
      await settle();
      expect(newRecordForm()).toBeNull();
      // …Alt+N opens the new record and moves the focus into it.
      key(search, { key: "n", code: "KeyN", altKey: true });
      await settle();
      await settle();
      expect(newRecordForm()).not.toBeNull();
      const button = [...view!.container.querySelectorAll("button")].find((b) => b.textContent === (screen === "users" ? "New user" : "New role"))!;
      expect(button.getAttribute("aria-keyshortcuts")).toBe("Alt+N N");
    });
  }
});

describe("sign-in with a set-up code", () => {
  it("asks for a new password, then signs in with it", async () => {
    window.history.replaceState(null, "", "/?email=hessa.clerk%40demo-trading.example");
    const calls = mockFetch((_m, url, body) => {
      if (url === "/api/auth/session") return { status: 200, body: { authenticated: false } };
      const list = listReply(_m, url);
      if (list) return list;
      const b = body as Record<string, string>;
      if (!b.newPassword) return { status: 409, body: { title: "Choose a new password to finish signing in.", code: "auth.passwordChangeRequired" } };
      return { status: 200, body: session(["identity.users.read"]) };
    });
    view = await render(<App language="en" />);
    await settle();
    const password = view.container.querySelector<HTMLInputElement>('input[name="password"]')!;
    expect(document.activeElement).toBe(password);
    setInput(password, "K7QM-3XRA-PZ9D");
    await submit(view.container);
    await settle();
    const next = view.container.querySelector<HTMLInputElement>('input[name="newPassword"]')!;
    expect(document.activeElement).toBe(next);
    setInput(next, "Hessa-Own-Pass-1");
    setInput(view.container.querySelector<HTMLInputElement>('input[name="repeatPassword"]')!, "Different-Pass-1");
    await submit(view.container);
    expect(view.container.textContent).toContain("The two new passwords differ.");
    setInput(view.container.querySelector<HTMLInputElement>('input[name="repeatPassword"]')!, "Hessa-Own-Pass-1");
    await submit(view.container);
    await settle();
    const last = calls.filter((c) => c.url === "/api/auth/sign-in").at(-1)!;
    expect(last.body).toEqual({ email: "hessa.clerk@demo-trading.example", password: "K7QM-3XRA-PZ9D", newPassword: "Hessa-Own-Pass-1" });
    expect(view.container.textContent).toContain("Welcome");
  });
});

describe("sign-in with a set-up code in the person's own language", () => {
  it("shows the step that finishes an Arabic-speaking owner's first sign-in in Arabic, right to left, on an English browser", async () => {
    // Critic p00 round 26: the owner of a new workspace, created with Arabic, chose the new
    // password on an English, left-to-right screen; home only then opened in Arabic.
    window.history.replaceState(null, "", "/?email=owner%40emptyco.example");
    const calls = mockFetch((_m, url, body) => {
      if (url === "/api/auth/session") return { status: 200, body: { authenticated: false } };
      const list = listReply(_m, url);
      if (list) return list;
      const b = body as Record<string, string>;
      if (!b.newPassword) return { status: 409, body: { title: "Choose a new password to finish signing in.", code: "auth.passwordChangeRequired", language: "ar" } };
      return { status: 200, body: session(["identity.users.read"]) };
    });
    view = await render(<App language="en" />);
    await settle();
    expect(document.documentElement.dir).toBe("ltr");
    setInput(view.container.querySelector<HTMLInputElement>('input[name="password"]')!, "K7QM-3XRA-PZ9D");
    await submit(view.container);
    await settle();
    expect(document.documentElement.lang).toBe("ar");
    expect(document.documentElement.dir).toBe("rtl");
    const next = view.container.querySelector<HTMLInputElement>('input[name="newPassword"]')!;
    expect(document.activeElement).toBe(next);
    const text = view.container.textContent ?? "";
    expect(text).not.toContain("New password");
    expect(text).not.toContain("Choose a new password");
    expect(text).toMatch(/\p{Script=Arabic}/u);
    setInput(next, "Owner-Own-Pass-1");
    setInput(view.container.querySelector<HTMLInputElement>('input[name="repeatPassword"]')!, "Owner-Own-Pass-1");
    await submit(view.container);
    await settle();
    const last = calls.filter((c) => c.url === "/api/auth/sign-in").at(-1)!;
    expect(last.body).toEqual({ email: "owner@emptyco.example", password: "K7QM-3XRA-PZ9D", newPassword: "Owner-Own-Pass-1" });
  });

  it("stays in the screen's language when the answer names none or the same one", async () => {
    window.history.replaceState(null, "", "/?email=hessa.clerk%40demo-trading.example");
    mockFetch((_m, url) => {
      if (url === "/api/auth/session") return { status: 200, body: { authenticated: false } };
      const list = listReply(_m, url);
      if (list) return list;
      return { status: 409, body: { title: "Choose a new password to finish signing in.", code: "auth.passwordChangeRequired", language: "xx" } };
    });
    view = await render(<App language="en" />);
    await settle();
    setInput(view.container.querySelector<HTMLInputElement>('input[name="password"]')!, "K7QM-3XRA-PZ9D");
    await submit(view.container);
    await settle();
    expect(document.documentElement.dir).toBe("ltr");
    expect(view.container.textContent).toContain("Choose a new password");
  });
});

describe("identity form keys", () => {
  it("save with Ctrl+Enter or Ctrl+S, the S matched by key position so an Arabic layout saves too, and close with Escape", () => {
    const run = (init: KeyboardEventInit) => {
      let saved = 0;
      let closed = 0;
      const event = new KeyboardEvent("keydown", { cancelable: true, ...init });
      formKeys(event as unknown as Parameters<typeof formKeys>[0], () => saved++, () => closed++);
      return { saved, closed, prevented: event.defaultPrevented };
    };
    expect(run({ ctrlKey: true, key: "Enter", code: "Enter" })).toEqual({ saved: 1, closed: 0, prevented: true });
    expect(run({ ctrlKey: true, key: "s", code: "KeyS" })).toEqual({ saved: 1, closed: 0, prevented: true });
    // Arabic layout: the S key types "س".
    expect(run({ ctrlKey: true, key: "س", code: "KeyS" })).toEqual({ saved: 1, closed: 0, prevented: true });
    expect(run({ metaKey: true, key: "س", code: "KeyS" })).toEqual({ saved: 1, closed: 0, prevented: true });
    expect(run({ key: "Escape", code: "Escape" })).toEqual({ saved: 0, closed: 1, prevented: true });
    // Typing an "s", or AltGr (Ctrl+Alt) characters, never saves.
    expect(run({ key: "s", code: "KeyS" })).toEqual({ saved: 0, closed: 0, prevented: false });
    expect(run({ ctrlKey: true, altKey: true, key: "s", code: "KeyS" })).toEqual({ saved: 0, closed: 0, prevented: false });
  });
});

describe("my account", () => {
  it("lets a new device of one's own in with its device code, checked before sending, with the server's refusal shown", async () => {
    // Critic p03 round 12: on a new laptop behind a shared address the person was paused with their
    // right password; signed in elsewhere they now let that laptop in with the code it shows.
    window.history.replaceState(null, "", "/identity/me");
    let answer: { status: number; body: unknown } = { status: 200, body: { until: "2026-10-19T09:00:00Z" } };
    const calls = mockFetch((method, url) => {
      if (url === "/api/auth/session") return { status: 200, body: session(["identity.profile.update"]) };
      if (method === "POST" && url === "/api/identity/me/devices/approve") return answer;
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    await act(async () => new Promise((r) => setTimeout(r, 50)));
    const form = view.container.querySelector<HTMLElement>(".id-device-approval")!;
    expect(form.querySelector("h2")!.textContent).toBe("Let a device sign in");
    const code = form.querySelector<HTMLInputElement>('input[name="deviceCode"]')!;
    expect(code.getAttribute("dir")).toBe("ltr");
    // Not a device code: said on the field, nothing sent.
    setInput(code, "K7QM-3XR0");
    key(code, { key: "Enter", ctrlKey: true });
    await settle();
    expect(document.getElementById((code.getAttribute("aria-describedby") ?? "").split(" ")[0]!)?.textContent).toContain("eight-character device code");
    expect(calls.some((c) => c.url === "/api/identity/me/devices/approve")).toBe(false);
    // A code typed in lower case without its hyphen is sent as typed (upper-cased on screen).
    setInput(code, "k7qm3xra");
    key(code, { key: "Enter", ctrlKey: true });
    await settle();
    await settle();
    const sent = calls.filter((c) => c.method === "POST" && c.url === "/api/identity/me/devices/approve");
    expect(sent).toHaveLength(1);
    expect(sent[0]!.body).toEqual({ code: "K7QM3XRA" });
    expect(form.querySelector('[role="status"]')!.textContent).toContain("That device can now sign in with its password until");
    expect(code.value).toBe("");
    // A session signed in long ago is refused by the server, which says why.
    answer = { status: 403, body: { title: "For your safety, sign in again on this device before letting another device in.", code: "auth.recentSignInRequiredDevice" } };
    setInput(code, "K7QM-3XRA");
    key(code, { key: "Enter", ctrlKey: true });
    await settle();
    await settle();
    expect(form.querySelector('[role="alert"]')!.textContent).toBe("For your safety, sign in again on this device before letting another device in.");
  });

  it("shows the team's sign-in address for the user's own e-mail domain, in both languages", async () => {
    for (const language of ["en", "ar"] as const) {
      window.history.replaceState(null, "", "/identity/me");
      mockFetch((_m, url) => {
        if (url === "/api/auth/session") return { status: 200, body: session(all, language) };
        return listReply(_m, url) ?? { status: 404, body: {} };
      });
      view = await render(<App language={language} />);
      await settle();
      const address = view.container.querySelector('[data-testid="team-address"]')!;
      expect(address.textContent).toBe(`${window.location.origin}/?domain=demo-trading.example`);
      expect(address.getAttribute("dir")).toBe("ltr");
      expect(view.container.textContent).toContain(language === "en" ? "Team sign-in address" : "عنوان تسجيل الدخول لفريقك");
      view.unmount();
      view = undefined;
    }
  });

  it("changes the password with the form keys and shows each refusal on its field, linked to the input", async () => {
    window.history.replaceState(null, "", "/identity/me");
    const calls = mockFetch((method, url) => {
      if (url === "/api/auth/session") return { status: 200, body: session(["identity.profile.update"]) };
      if (method === "POST" && url === "/api/auth/sign-in")
        return { status: 400, body: { title: "The request is not valid.", status: 400, errors: { newPassword: [{ code: "passwordReused", message: "Choose a password you have not used before." }] } } };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    await act(async () => new Promise((r) => setTimeout(r, 50)));

    const input = (name: string) => view!.container.querySelector<HTMLInputElement>(`form input[name="${name}"]`)!;
    const message = (name: string) => {
      const el = input(name);
      const ids = (el.getAttribute("aria-describedby") ?? "").split(" ").filter(Boolean);
      return ids.map((id) => document.getElementById(id)?.textContent ?? "").join(" ");
    };
    expect(view.container.querySelector('label[for="' + input("current").id + '"]')?.textContent).toBe("Current password");

    // Ctrl+Enter submits; the local checks speak on their fields.
    setInput(input("new"), "short");
    key(input("new"), { key: "Enter", ctrlKey: true });
    await settle();
    expect(message("current")).toBe("Enter your current password.");
    expect(input("current").getAttribute("aria-invalid")).toBe("true");
    expect(message("new")).toContain("10");
    expect(calls.some((c) => c.url === "/api/auth/sign-in")).toBe(false);

    // The server's refusal of the new password lands on the new password's field (Ctrl+S, by key position).
    setInput(input("current"), "Old-Pass-2026");
    setInput(input("new"), "Demo-Pass-2026");
    setInput(input("repeat"), "Demo-Pass-2026");
    key(input("repeat"), { key: "س", code: "KeyS", ctrlKey: true });
    await settle();
    await settle();
    expect(calls.filter((c) => c.method === "POST" && c.url === "/api/auth/sign-in")).toHaveLength(1);
    expect(message("new")).toBe("Choose a password you have not used before.");
    expect(message("current")).toBe("");
  });
});

// Roles per company on screen (p03 round 4): the user panel lists the roles a person holds in one
// company, adds and removes them, saves them with the record, sets where the person starts work,
// and the access view says in which company each permission counts.
describe("roles in one company and the default company", () => {
  const dxb = { id: "c-dxb", code: "DXB", legalNameEn: "Dubai Trading LLC", legalNameAr: "دبي للتجارة ذ.م.م" };
  const jafza = { id: "c-jfz", code: "JFZ", legalNameEn: "Jebel Ali FZE", legalNameAr: "جبل علي م.م.ح" };
  const target = { id: "u-acc", email: "hessa@demo-trading.example", displayName: "Hessa", language: "en", isActive: true, roleIds: [], lastSignInAt: null, createdAt: "2026-10-03T00:00:00Z", version: 7, pendingSetup: false, companyRoles: [{ roleId: "r-clerk", companyId: "c-dxb" }], rolesElsewhere: false };

  async function openPanel(permissions: string[], user: Record<string, unknown>, extra?: (m: string, url: string, body: unknown) => { status: number; body: unknown } | undefined) {
    window.history.replaceState(null, "", `/identity/users?open=${user.id as string}`);
    const calls = mockFetch((m, url, body) => {
      const special = extra?.(m, url, body);
      if (special) return special;
      if (url === "/api/auth/session") return { status: 200, body: session(permissions) };
      const list = listReply(m, url);
      if (list) return list;
      if (url.startsWith("/api/identity/users?")) return { status: 200, body: { items: [], total: 0 } };
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk], total: 2 } };
      if (url === "/api/identity/companies") return { status: 200, body: [dxb, jafza] };
      if (url === `/api/identity/users/${user.id as string}/default-company` && m === "GET") return { status: 200, body: { userId: user.id, companyId: null, companies: [dxb, jafza], version: 0 } };
      if (url === `/api/identity/users/${user.id as string}` && m === "GET") return { status: 200, body: user };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    await settle();
    return calls;
  }

  it("lists, adds and saves roles in one company, and the company the person starts in", async () => {
    const calls = await openPanel(all, target, (m, url, body) => {
      if (m === "PUT" && url === "/api/identity/users/u-acc") return { status: 200, body: { ...target, ...(body as object), version: 8 } };
      if (m === "PUT" && url === "/api/identity/users/u-acc/default-company") return { status: 200, body: { userId: "u-acc", companyId: "c-jfz", companies: [dxb, jafza], version: 3 } };
      return undefined;
    });
    const aside = view!.container.querySelector("aside")!;
    const table = aside.querySelector(".id-company-roles-table")!;
    expect(table.textContent).toContain("DXB · Dubai Trading LLC");
    expect(table.textContent).toContain("Contacts clerk");
    // Add the clerk role in JAFZA from the add line.
    const company = aside.querySelector<HTMLSelectElement>('select[name="companyRoleCompany"]')!;
    await act(async () => {
      company.value = "c-jfz";
      company.dispatchEvent(new Event("change", { bubbles: true }));
    });
    const role = aside.querySelector<HTMLSelectElement>('select[name="companyRoleRole"]')!;
    await act(async () => {
      role.value = "r-clerk";
      role.dispatchEvent(new Event("change", { bubbles: true }));
    });
    const add = [...aside.querySelectorAll("button")].find((b) => b.textContent === "Add")!;
    await act(async () => add.click());
    expect(aside.querySelector(".id-company-roles-table")!.textContent).toContain("JFZ · Jebel Ali FZE");
    // Start work in JAFZA.
    const starts = aside.querySelector<HTMLSelectElement>('select[name="defaultCompany"]')!;
    await act(async () => {
      starts.value = "c-jfz";
      starts.dispatchEvent(new Event("change", { bubbles: true }));
    });
    await submit(aside);
    await settle();
    const put = calls.find((c) => c.method === "PUT" && c.url === "/api/identity/users/u-acc")!;
    expect((put.body as { companyRoles: unknown[] }).companyRoles).toEqual([
      { roleId: "r-clerk", companyId: "c-dxb" },
      { companyId: "c-jfz", roleId: "r-clerk" },
    ]);
    const start = calls.find((c) => c.method === "PUT" && c.url === "/api/identity/users/u-acc/default-company")!;
    expect(start.body).toEqual({ companyId: "c-jfz", version: 0 });
  });

  it("chooses no role in one company until the person picks one: Add and Enter grant nothing, not even the first role by name", async () => {
    // Critic p03 round 11: Administrator (first by name) was preselected, so Add staged the strongest role.
    await openPanel(all, target, () => undefined);
    const aside = view!.container.querySelector("aside")!;
    const before = aside.querySelector(".id-company-roles-table")!.textContent;
    const role = aside.querySelector<HTMLSelectElement>('select[name="companyRoleRole"]')!;
    expect(role.value).toBe("");
    expect(role.selectedOptions[0]!.textContent).toBe("Choose a role");
    const add = [...aside.querySelectorAll<HTMLButtonElement>("button")].find((b) => b.textContent === "Add")!;
    expect(add.disabled).toBe(true);
    key(role, { key: "Enter" });
    await settle();
    expect(aside.querySelector(".id-company-roles-table")!.textContent).toBe(before);
    const company = aside.querySelector<HTMLSelectElement>('select[name="companyRoleCompany"]')!;
    await act(async () => {
      company.value = "c-jfz";
      company.dispatchEvent(new Event("change", { bubbles: true }));
    });
    expect(role.value).toBe("");
    await act(async () => {
      role.value = "r-clerk";
      role.dispatchEvent(new Event("change", { bubbles: true }));
    });
    expect(add.disabled).toBe(false);
  });

  it("removes a role in one company by keyboard-reachable button and sends no company roles when they did not change", async () => {
    const calls = await openPanel(all, target, (m, url, body) =>
      m === "PUT" && url === "/api/identity/users/u-acc" ? { status: 200, body: { ...target, ...(body as object), version: 8 } } : undefined,
    );
    const aside = view!.container.querySelector("aside")!;
    await submit(aside);
    await settle();
    expect(calls.find((c) => c.method === "PUT")!.body).not.toHaveProperty("companyRoles");
    const remove = aside.querySelector<HTMLButtonElement>('button[aria-label="Remove DXB · Dubai Trading LLC · Contacts clerk"]')!;
    await act(async () => remove.click());
    expect(aside.querySelector(".id-company-roles-table")).toBeNull();
    await submit(aside);
    await settle();
    expect(calls.filter((c) => c.method === "PUT").at(-1)!.body).toHaveProperty("companyRoles", []);
  });

  it("shows read-only, with the reason, someone holding roles in companies the user does not work in", async () => {
    await openPanel(all, { ...target, companyRoles: [], rolesElsewhere: true });
    const buttons = [...view!.container.querySelectorAll("aside button")].map((b) => b.textContent);
    for (const hidden of ["Save", "Reset password…", "Sign out everywhere", "Add"]) expect(buttons).not.toContain(hidden);
    expect(view!.container.textContent).toContain("also holds roles in companies you do not work in");
    expect(view!.container.querySelector<HTMLSelectElement>('select[name="defaultCompany"]')!.disabled).toBe(true);
  });

  it("shows read-only someone whose role in one company grants a permission the user lacks", async () => {
    await openPanel(all.filter((p) => p !== "identity.users.resetPassword"), { ...target, companyRoles: [{ roleId: "r-admin", companyId: "c-dxb" }] });
    const buttons = [...view!.container.querySelectorAll("aside button")].map((b) => b.textContent);
    for (const hidden of ["Save", "Reset password…", "Sign out everywhere", "Remove"]) expect(buttons).not.toContain(hidden);
    expect(view!.container.textContent).toContain("only someone who holds all of them can change their account");
  });

  it("says in which company each permission counts", async () => {
    await openPanel(all, target, (_m, url) =>
      url === "/api/identity/users/u-acc/access"
        ? {
            status: 200,
            body: {
              userId: "u-acc",
              roles: [{ id: "r-clerk", nameEn: "Contacts clerk", nameAr: "كاتب جهات الاتصال", isSystem: false, companyId: "c-dxb" }],
              permissions: [{ key: "identity.users.read", module: "identity", label: "View users", moduleLabel: "Users and access", grantedBy: ["r-clerk"], grants: [{ roleId: "r-clerk", companyId: "c-dxb" }] }],
              companies: [dxb],
              rolesElsewhere: true,
            },
          }
        : undefined,
    );
    const tab = [...view!.container.querySelectorAll('aside [role="tab"]')].find((b) => b.textContent === "What they can do") as HTMLElement;
    await act(async () => tab.click());
    await settle();
    const text = view!.container.querySelector(".id-access")!.textContent!;
    expect(text).toContain("Contacts clerk (only in DXB · Dubai Trading LLC)");
    expect(text).toContain("count only while working in that company");
    expect(text).toContain("also holds roles in companies you do not work in");
  });
});

describe("the session follows the working company", () => {
  it("re-reads permissions and menu when the working company changes, so a role held in one company shows and hides its screens", async () => {
    window.history.replaceState(null, "", "/identity/users");
    let sessions = 0;
    mockFetch((m, url) => {
      if (url === "/api/auth/session") {
        sessions++;
        // In the second company the roles screen is not granted.
        return { status: 200, body: sessions === 1 ? session(all) : { ...session(all.filter((p) => !p.startsWith("identity.roles."))), menu: [session(all).menu[0]] } };
      }
      const list = listReply(m, url);
      if (list) return list;
      if (url.startsWith("/api/identity/users?")) return { status: 200, body: { items: [], total: 0 } };
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk], total: 2 } };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    const links = () => [...view!.container.querySelectorAll("nav a")].map((a) => a.getAttribute("href"));
    expect(links()).toContain("/identity/roles");
    await act(async () => {
      window.dispatchEvent(new CustomEvent("erp:workplace-changed", { detail: { companyId: "c-jfz" } }));
    });
    await settle();
    expect(sessions).toBe(2);
    expect(links()).not.toContain("/identity/roles");
  });
});

// Critic p03 round 8: a lost or stolen device kept signing in after "Reset password" and "Sign out
// everywhere", and no screen showed or removed a user's passkeys.
describe("a user's passkeys, for a lost or stolen device", () => {
  const worker = { id: "u-field", email: "field.rep@demo-trading.example", displayName: "Field Rep", language: "en", isActive: true, roleIds: ["r-clerk"], lastSignInAt: "2026-10-09T08:00:00Z", createdAt: "2026-10-03T00:00:00Z", version: 4, pendingSetup: false };
  const laptop = { id: "pk-laptop", name: "Shared laptop", createdAt: "2026-10-08T09:00:00Z", lastUsedAt: "2026-10-09T08:00:00Z", backedUp: false, version: 1 };
  const phone = { id: "pk-phone", name: "Phone", createdAt: "2026-10-08T10:00:00Z", lastUsedAt: null, backedUp: true, version: 1 };
  let calls: ReturnType<typeof mockFetch> = [];

  async function openWorker(permissions: string[], passkeys = [laptop, phone], language = "en") {
    let held = [...passkeys];
    window.history.replaceState(null, "", `/identity/users?open=${worker.id}`);
    calls = mockFetch((m, url, body) => {
      if (url === "/api/auth/session") return { status: 200, body: session(permissions, language) };
      const list = listReply(m, url);
      if (list) return list;
      if (url.startsWith("/api/identity/users?")) return { status: 200, body: { items: [], total: 0 } };
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk], total: 2 } };
      if (url === `/api/identity/users/${worker.id}`) return { status: 200, body: worker };
      if (m === "GET" && url === `/api/identity/users/${worker.id}/passkeys`) return { status: 200, body: held };
      if (m === "DELETE" && url.startsWith(`/api/identity/users/${worker.id}/passkeys`)) {
        const one = new URL(url, "http://x").searchParams.get("passkeyId");
        const removed = one ? held.filter((p) => p.id === one).length : held.length;
        held = one ? held.filter((p) => p.id !== one) : [];
        return { status: 200, body: { removed } };
      }
      if (m === "POST" && url.startsWith(`/api/identity/users/${worker.id}/sessions/revoke`)) {
        const removed = url.includes("removePasskeys=true") ? held.length : 0;
        if (removed) held = [];
        return { status: 200, body: { sessionsEnded: 2, passkeysRemoved: removed } };
      }
      if (m === "POST" && url === `/api/identity/users/${worker.id}/password`) {
        const removed = (body as { removePasskeys?: boolean }).removePasskeys ? held.length : 0;
        if (removed) held = [];
        return { status: 200, body: { mustChangePassword: true, setupCode: "ABCD-EFGH-JKLM", setupCodeExpiresAt: "2026-10-12T00:00:00Z", sessionsEnded: 1, passkeysRemoved: removed } };
      }
      if (url === `/api/identity/users/${worker.id}/sign-ins?take=100`)
        return {
          status: 200,
          body: {
            items: [
              { id: "a1", occurredAt: "2026-10-09T08:00:00Z", outcome: "succeeded", ipAddress: "10.0.0.7", userAgent: null, sessionActive: true, method: "passkey" },
              { id: "a2", occurredAt: "2026-10-08T08:00:00Z", outcome: "failed", ipAddress: "10.0.0.7", userAgent: null, sessionActive: false, method: "password" },
              { id: "a3", occurredAt: "2026-10-01T08:00:00Z", outcome: "succeeded", ipAddress: "10.0.0.7", userAgent: null, sessionActive: false, method: null },
            ],
            total: 3,
            paused: [],
          },
        };
      return { status: 404, body: {} };
    });
    view = await render(<App language={language as "en" | "ar"} />);
    await settle();
    await settle();
    await settle();
  }

  const aside = () => view!.container.querySelector("aside")!;
  const button = (root: ParentNode, name: string) =>
    [...root.querySelectorAll<HTMLButtonElement>("button")].find((b) => b.textContent === name || b.getAttribute("aria-label") === name);
  async function click(target: HTMLElement | undefined) {
    expect(target).toBeDefined();
    await act(async () => {
      target!.click();
      await new Promise((resolve) => setTimeout(resolve, 0));
    });
    await settle();
  }

  it("lists them in the panel and removes the lost laptop alone, after a question whose answer has the focus", async () => {
    await openWorker(all);
    const section = aside().querySelector("section.id-user-passkeys")!;
    expect(section.textContent).toContain("Passkeys (2)");
    // The panel's heading says so at once, whatever tab is open.
    expect(aside().querySelector(".id-badges")!.textContent).toContain("2 passkeys");
    expect(section.textContent).toContain("Shared laptop");
    expect(section.textContent).toContain("Phone");
    await click(button(section, "Remove the passkey Shared laptop"));
    const dialog = document.querySelector('[role="dialog"]')!;
    expect(dialog.textContent).toContain("Remove the passkey Shared laptop of Field Rep?");
    expect(document.activeElement?.textContent).toBe("Remove");
    await click(button(dialog, "Remove"));
    expect(calls.some((c) => c.method === "DELETE" && c.url === `/api/identity/users/${worker.id}/passkeys?passkeyId=pk-laptop`)).toBe(true);
    expect(aside().textContent).toContain("1 passkey removed.");
    expect(aside().querySelector("section.id-user-passkeys")!.textContent).not.toContain("Shared laptop");
    expect(aside().querySelector("section.id-user-passkeys")!.textContent).toContain("Passkeys (1)");
  });

  it("Remove all passkeys asks first, then removes every one", async () => {
    await openWorker(all);
    await click(button(aside(), "Remove all passkeys"));
    const dialog = document.querySelector('[role="dialog"]')!;
    expect(dialog.textContent).toContain("Remove every passkey of Field Rep?");
    await click(button(dialog, "Remove all passkeys"));
    expect(calls.some((c) => c.method === "DELETE" && c.url === `/api/identity/users/${worker.id}/passkeys`)).toBe(true);
    expect(aside().textContent).toContain("2 passkeys removed.");
    expect(aside().textContent).toContain("No passkeys: this user signs in with a password.");
  });

  it("Sign out everywhere asks, with removing the passkeys ticked, and says what it did", async () => {
    await openWorker(all);
    await click(button(aside(), "Sign out everywhere…"));
    const dialog = document.querySelector('[role="dialog"]')!;
    expect(dialog.textContent).toContain("Sign Field Rep out everywhere?");
    const box = dialog.querySelector<HTMLInputElement>('input[type="checkbox"]')!;
    expect(box.checked).toBe(true);
    expect(box.parentElement!.textContent).toContain("Also remove their 2 passkeys, so a lost or stolen device cannot sign back in");
    expect(document.activeElement?.textContent).toBe("Sign out everywhere");
    await click(button(dialog, "Sign out everywhere"));
    expect(calls.some((c) => c.method === "POST" && c.url === `/api/identity/users/${worker.id}/sessions/revoke?removePasskeys=true`)).toBe(true);
    expect(aside().textContent).toContain("2 sessions ended. 2 passkeys removed.");
    expect(aside().querySelector("section.id-user-passkeys")!.textContent).toContain("Passkeys (0)");
  });

  it("Sign out everywhere can keep the passkeys when the box is cleared, and asks nothing when there are none", async () => {
    await openWorker(all);
    await click(button(aside(), "Sign out everywhere…"));
    const dialog = document.querySelector('[role="dialog"]')!;
    await click(dialog.querySelector<HTMLInputElement>('input[type="checkbox"]')!);
    await click(button(dialog, "Sign out everywhere"));
    expect(calls.some((c) => c.method === "POST" && c.url === `/api/identity/users/${worker.id}/sessions/revoke`)).toBe(true);
    expect(aside().textContent).toContain("2 sessions ended.");
    expect(aside().textContent).not.toContain("removed");
    view?.unmount();
    view = undefined;
    await openWorker(all, []);
    await click(button(aside(), "Sign out everywhere"));
    expect(document.querySelector('[role="dialog"]')).toBeNull();
    expect(calls.some((c) => c.method === "POST" && c.url === `/api/identity/users/${worker.id}/sessions/revoke`)).toBe(true);
  });

  it("Reset password offers removing the passkeys too (not ticked), and the set-up code notice says they were removed", async () => {
    await openWorker(all);
    await click(button(aside(), "Reset password…"));
    const fieldset = aside().querySelector("fieldset.id-method")!;
    const box = [...fieldset.querySelectorAll<HTMLInputElement>('input[type="checkbox"]')][0]!;
    expect(box.checked).toBe(false);
    await click(box);
    await click(button(fieldset, "Reset password"));
    const reset = calls.find((c) => c.method === "POST" && c.url === `/api/identity/users/${worker.id}/password`)!;
    expect(reset.body).toEqual({ removePasskeys: true });
    expect(aside().querySelector('[data-testid="setup-code"]')!.textContent).toBe("ABCD-EFGH-JKLM");
    expect(aside().textContent).toContain("2 passkeys removed.");
  });

  it("shows the passkeys without any way to remove them to a user who may not change users", async () => {
    await openWorker(all.filter((p) => p !== "identity.users.update"));
    const section = aside().querySelector("section.id-user-passkeys")!;
    expect(section.textContent).toContain("Shared laptop");
    expect(button(section, "Remove the passkey Shared laptop")).toBeUndefined();
    expect(button(aside(), "Remove all passkeys")).toBeUndefined();
    expect(button(aside(), "Sign out everywhere…")).toBeUndefined();
    // Every role reads as not changeable on the read-only record, also those the reader could give
    // elsewhere (critic p03 round 8: Clerk and Read-only looked editable).
    const labels = [...aside().querySelectorAll(".id-roles-list label")];
    expect(labels.length).toBeGreaterThan(0);
    for (const label of labels) expect(label.classList.contains("id-disabled")).toBe(true);
    // And every box is itself disabled, also one the reader could tick elsewhere (critic p03 round 9:
    // the held Read-only box reported disabled=false inside the disabled group).
    for (const box of aside().querySelectorAll<HTMLInputElement>('.id-roles-list input[type="checkbox"]')) expect(box.disabled).toBe(true);
    // Resetting the password is its own permission, and it can take the passkeys with it.
    await click(button(aside(), "Reset password…"));
    expect(aside().querySelector("fieldset.id-method")!.textContent).toContain("Also remove their 2 passkeys");
  });

  it("the sign-in history says which sign-ins used a passkey, in English and Arabic", async () => {
    await openWorker(all);
    await click(button(aside(), "Sign-in history"));
    const rows = [...aside().querySelectorAll(".id-history-table tbody tr")].map((r) => r.textContent);
    expect(rows[0]).toContain("Passkey");
    expect(rows[0]).toContain("Signed in now");
    expect(rows[1]).toContain("Password");
    expect(rows[2]).not.toContain("Password");
    expect(rows[2]).not.toContain("Passkey");
    view?.unmount();
    view = undefined;
    await openWorker(all, [laptop], "ar");
    expect(aside().querySelector("section.id-user-passkeys")!.textContent).toContain("مفاتيح المرور");
    await click(button(aside(), "سجل الدخول"));
    expect(aside().querySelector(".id-history-table tbody tr")!.textContent).toContain("مفتاح مرور");
  });
});

describe("account actions keep the open record saveable", () => {
  // Critic p03 round 10: Allow sign-in again bumped the user's version, the form kept the old one,
  // and the next save (unticking Active) was refused as changed by someone else.
  const paused = { id: "u-paused", email: "paused@demo-trading.example", displayName: "Paused User", language: "en", isActive: true, roleIds: ["r-clerk"], lastSignInAt: "2026-10-09T08:00:00Z", createdAt: "2026-10-03T00:00:00Z", version: 4, pendingSetup: false, companyRoles: [] };

  async function openPaused(renamedElsewhere: boolean, language: "en" | "ar" = "en") {
    let current = { ...paused };
    let blocked = true;
    let approvedUntil: string | null = null;
    window.history.replaceState(null, "", `/identity/users?open=${paused.id}`);
    const calls = mockFetch((m, url, body) => {
      if (url === "/api/auth/session") return { status: 200, body: session(all, language) };
      const list = listReply(m, url);
      if (list) return list;
      if (url.startsWith("/api/identity/users?")) return { status: 200, body: { items: [], total: 0 } };
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk], total: 2 } };
      if (m === "GET" && url === `/api/identity/users/${paused.id}`) return { status: 200, body: current };
      if (m === "GET" && url === `/api/identity/users/${paused.id}/passkeys`) return { status: 200, body: [] };
      if (m === "POST" && url === `/api/identity/users/${paused.id}/devices/approve`) {
        approvedUntil = "2026-10-09T10:00:00Z";
        return { status: 200, body: { until: approvedUntil } };
      }
      if (m === "POST" && url === `/api/identity/users/${paused.id}/unblock`) {
        blocked = false;
        // The row changes (its version) and, in the control, someone else renamed the user meanwhile.
        current = { ...current, version: current.version + 1, ...(renamedElsewhere ? { displayName: "Renamed Elsewhere" } : {}) };
        return { status: 204, body: null };
      }
      if (m === "PUT" && url === `/api/identity/users/${paused.id}`) {
        const sent = body as { version: number; isActive: boolean };
        if (sent.version !== current.version) return { status: 409, body: { code: "concurrency", title: "Someone else changed this record after you opened it." } };
        current = { ...current, isActive: sent.isActive, version: current.version + 1 };
        return { status: 200, body: current };
      }
      if (url === `/api/identity/users/${paused.id}/sign-ins?take=100`)
        return {
          status: 200,
          body: {
            items: [
              { id: "s1", occurredAt: "2026-10-09T08:10:00Z", outcome: "succeeded", ipAddress: "172.21.0.1", userAgent: null, sessionActive: true, method: "password", addressKind: "gateway", device: "AbC123" },
              { id: "s2", occurredAt: "2026-10-09T08:05:00Z", outcome: "failed", ipAddress: "172.21.0.1", userAgent: "attacker-script/1.0", sessionActive: false, method: "password", addressKind: "gateway", device: null },
              { id: "s3", occurredAt: "2026-10-09T08:00:00Z", outcome: "failed", ipAddress: "10.0.0.9", userAgent: null, sessionActive: false, method: "password", addressKind: "client", device: null },
            ],
            total: 3,
            paused: blocked
              ? [
                  { source: "10.0.0.9", until: "2026-10-09T09:00:00Z", failures: 5, kind: "client" },
                  { source: "172.21.0.1", until: "2026-10-09T09:05:00Z", failures: 5, kind: "gateway" },
                ]
              : [],
            deviceApprovalUntil: approvedUntil,
          },
        };
      return { status: 404, body: {} };
    });
    view = await render(<App language={language} />);
    await settle();
    await settle();
    await settle();
    return calls;
  }

  const click = async (target: HTMLElement | undefined) => {
    expect(target).toBeDefined();
    await act(async () => {
      target!.click();
      await new Promise((resolve) => setTimeout(resolve, 0));
    });
    await settle();
    await settle();
  };
  const tab = (name: string) => [...view!.container.querySelectorAll<HTMLButtonElement>('[role="tab"]')].find((b) => b.textContent === name);
  const buttonNamed = (name: string) => [...view!.container.querySelectorAll<HTMLButtonElement>("aside button")].find((b) => b.textContent === name);

  async function unblockThenDeactivate() {
    await click(tab("Sign-in history"));
    await click(buttonNamed("Allow sign-in again"));
    await click(tab("Details"));
    const active = view!.container.querySelector<HTMLInputElement>('aside input[name="isActive"]')!;
    expect(active.checked).toBe(true);
    await click(active);
    key(active, { key: "Enter", code: "Enter", ctrlKey: true });
    await settle();
    await settle();
  }

  it("Allow sign-in again, then untick Active and save: saved, with the version the unblock left", async () => {
    const calls = await openPaused(false);
    await unblockThenDeactivate();
    const puts = calls.filter((c) => c.method === "PUT" && c.url === `/api/identity/users/${paused.id}`);
    expect(puts).toHaveLength(1);
    expect((puts[0]!.body as { version: number; isActive: boolean })).toMatchObject({ version: 5, isActive: false });
    expect(view!.container.textContent).not.toContain("Someone else changed this record");
  });

  it("the sign-in history names a shared gateway and a known device, and says how to let one person in, in English and Arabic", async () => {
    // Critic p03 round 11: the attacker's script and the owner's laptop showed the same gateway
    // address; nothing said the address was shared, nor that Allow sign-in again lets the attacker in too.
    await openPaused(false);
    await click(tab("Sign-in history"));
    const rows = [...view!.container.querySelectorAll(".id-history-table tbody tr")].map((r) => r.textContent ?? "");
    expect(rows[0]).toContain("172.21.0.1 · shared gateway · known device \u2068AbC123\u2069");
    expect(rows[1]).toContain("172.21.0.1 · shared gateway");
    expect(rows[1]).not.toContain("known device");
    expect(rows[2]).toContain("10.0.0.9");
    expect(rows[2]).not.toContain("shared");
    const notice = view!.container.querySelector("aside .id-notice.warn")!;
    const items = [...notice.querySelectorAll("li")].map((li) => li.textContent ?? "");
    expect(items[0]).toContain("10.0.0.9");
    expect(items[0]).not.toContain("shared");
    expect(items[1]).toContain("172.21.0.1 · shared gateway");
    expect(notice.querySelector(".id-address-kind")!.getAttribute("title")).toContain("does not tell people apart");
    expect(notice.textContent).toContain("give them a new set-up code with Reset password…");
    view?.unmount();
    view = undefined;
    await openPaused(false, "ar");
    await click(tab("سجل الدخول"));
    const arabic = view!.container.querySelector("aside .id-history")!.textContent ?? "";
    expect(arabic).toContain("بوابة مشتركة");
    expect(arabic).toContain("جهاز معروف");
    expect(arabic).toContain("أعطه رمز إعداد جديدًا");
    expect(arabic).not.toMatch(/shared|device|set-up/);
  });

  it("lets one device in with the code its paused sign-in screen shows, from the sign-in history, in English and Arabic", async () => {
    const calls = await openPaused(false);
    await click(tab("Sign-in history"));
    const form = view!.container.querySelector<HTMLElement>("aside .id-device-approval")!;
    expect(form).not.toBeNull();
    expect(form.textContent).toContain("nobody else behind the address gets in");
    const code = form.querySelector<HTMLInputElement>('input[name="deviceCode"]')!;
    setInput(code, "K7QM-3XRA");
    // Plain Enter in the record panel lets the device in (the panel's own keys do not take it).
    key(code, { key: "Enter", code: "Enter" });
    await settle();
    await settle();
    const sent = calls.filter((c) => c.method === "POST" && c.url === `/api/identity/users/${paused.id}/devices/approve`);
    expect(sent).toHaveLength(1);
    expect(sent[0]!.body).toEqual({ code: "K7QM-3XRA" });
    // The history is read again and says a device let in may sign in until when.
    expect(view!.container.querySelector("aside .id-history")!.textContent).toContain("A device let in with its code can sign in until");
    view?.unmount();
    view = undefined;
    await openPaused(false, "ar");
    await click(tab("سجل الدخول"));
    const arabic = view!.container.querySelector("aside .id-device-approval")!.textContent ?? "";
    expect(arabic).toContain("السماح لجهاز بتسجيل الدخول");
    expect(arabic).toContain("رمز الجهاز");
    expect(arabic).not.toMatch(/[A-Za-z]/);
  });

  it("the control: when someone else changed a field meanwhile, the save is still refused as changed elsewhere", async () => {
    const calls = await openPaused(true);
    await unblockThenDeactivate();
    const puts = calls.filter((c) => c.method === "PUT" && c.url === `/api/identity/users/${paused.id}`);
    expect(puts).toHaveLength(1);
    expect((puts[0]!.body as { version: number }).version).toBe(4);
    expect(view!.container.textContent).toContain("Someone else changed this record");
  });
});

// G2 on screen, the sign-in history's own actions (critic p03 rounds 13 and 14, gate-backlog row 1): the 'Let a device sign in'
// form, its 'Let it in' button and its palette command identity.users.approveDevice, and 'Allow sign-in again' with its command,
// are offered exactly to someone the server lets do them (identity.users.update, and the user within their own access), never to
// someone who may only read the history. The same for the record's other server-guarded actions from the history tab (Reset
// password, Sign out everywhere, Delete user) and for deactivating (Active on Details). scripts/identity-plant-self-test.mjs plants
// each of these faults and requires this block to catch it.
describe("the sign-in history offers its server-guarded actions only to those the server lets do them", () => {
  const strong = { ...clerk, id: "r-strong", nameEn: "Workspace manager", nameAr: "مدير مساحة العمل", permissions: ["identity.users.read", "tenancy.tenant.update"] };
  const target = { id: "u-gate", email: "paused.gate@demo-trading.example", displayName: "Paused Gate", language: "en", isActive: true, roleIds: ["r-clerk"], lastSignInAt: "2026-10-09T08:00:00Z", createdAt: "2026-10-03T00:00:00Z", version: 2, pendingSetup: false, companyRoles: [] };
  type HistoryState = "paused on a shared gateway" | "a device let in and waiting";
  const states: HistoryState[] = ["paused on a shared gateway", "a device let in and waiting"];
  const reader = ["identity.users.read", "identity.roles.read", "identity.signIns.read"];

  async function openHistory(permissions: string[], user: Record<string, unknown>, state: HistoryState) {
    window.history.replaceState(null, "", `/identity/users?open=${user.id as string}`);
    const calls = mockFetch((m, url) => {
      if (url === "/api/auth/session") return { status: 200, body: session(permissions) };
      const list = listReply(m, url);
      if (list) return list;
      if (url.startsWith("/api/identity/users?")) return { status: 200, body: { items: [], total: 0 } };
      if (url === "/api/identity/roles" || url.startsWith("/api/identity/roles?")) return { status: 200, body: { items: [admin, clerk, strong], total: 3 } };
      if (m === "GET" && url === `/api/identity/users/${user.id as string}`) return { status: 200, body: user };
      if (m === "GET" && url === `/api/identity/users/${user.id as string}/passkeys`) return { status: 200, body: [] };
      if (url === `/api/identity/users/${user.id as string}/sign-ins?take=100`)
        return {
          status: 200,
          body: {
            items: [{ id: "s1", occurredAt: "2026-10-09T08:05:00Z", outcome: "failed", ipAddress: "172.21.0.1", userAgent: null, sessionActive: false, method: "password", addressKind: "gateway", device: null }],
            total: 1,
            paused: state === "paused on a shared gateway" ? [{ source: "172.21.0.1", until: "2026-10-09T09:05:00Z", failures: 5, kind: "gateway" }] : [],
            deviceApprovalUntil: state === "a device let in and waiting" ? "2026-10-09T10:00:00Z" : null,
          },
        };
      return { status: 404, body: {} };
    });
    view = await render(<App language="en" />);
    await settle();
    await settle();
    await settle();
    const tab = [...view.container.querySelectorAll<HTMLButtonElement>('[role="tab"]')].find((b) => b.textContent === "Sign-in history");
    expect(tab, "the history tab is offered to everyone holding identity.signIns.read").toBeDefined();
    await act(async () => {
      tab!.click();
      await new Promise((resolve) => setTimeout(resolve, 0));
    });
    await settle();
    await settle();
    // Not blind: the history the gate judges is on screen, with the state that offers the actions to those who may.
    const history = view.container.querySelector("aside .id-history");
    expect(history, "the sign-in history is shown").not.toBeNull();
    if (state === "paused on a shared gateway") expect(history!.querySelector(".id-notice.warn")?.textContent).toContain("172.21.0.1");
    else expect(history!.textContent).toContain("A device let in with its code can sign in until");
    return calls;
  }

  /** Every title the command palette offers for a query, in every group, with the group's name. */
  async function paletteOffers(query: string) {
    key(document.activeElement ?? document.body, { code: "KeyK", key: "k", ctrlKey: true });
    await settle();
    const input = document.querySelector<HTMLInputElement>('[role="dialog"].palette input[role="combobox"]');
    expect(input, "the palette opens").not.toBeNull();
    setInput(input!, query);
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 200));
    });
    await settle();
    const titles = [...document.querySelectorAll<HTMLElement>('.palette [role="group"]')].flatMap((group) =>
      [...group.querySelectorAll<HTMLElement>('[role="option"]')].map((o) => `${group.getAttribute("aria-label") ?? ""}: ${o.querySelector(".palette-option-title")?.textContent ?? ""}`),
    );
    key(document.activeElement ?? document.body, { code: "Escape", key: "Escape" });
    await settle();
    return titles;
  }

  type Offered = { approve: boolean; unblock: boolean; reset: boolean; signOut: boolean; deactivate: boolean };
  async function offered(state: HistoryState, permissions: string[]): Promise<Offered> {
    // The module action that picks a user to let in again (from anywhere) follows the permission alone; the server judges the user.
    const anywhere = (await paletteOffers("Allow a user")).some((t) => t === "Actions: Allow a user to sign in again");
    expect(anywhere, "the palette's 'Allow a user to sign in again' follows identity.users.update").toBe(permissions.includes("identity.users.update"));
    const aside = view!.container.querySelector("aside")!;
    const buttons = [...aside.querySelectorAll("button")].map((b) => b.textContent ?? "");
    const form = aside.querySelector(".id-device-approval");
    const approve = form !== null || buttons.includes("Let it in") || aside.querySelector('input[name="deviceCode"]') !== null;
    const unblock = buttons.includes("Allow sign-in again");
    // The shared-address advice tells someone who has the form to enter the code below; to anyone else it says who can.
    const hint = aside.querySelector(".id-shared-hint")?.textContent ?? "";
    if (state === "paused on a shared gateway") expect(hint.includes("enter the device code their sign-in screen shows below"), `${state}: the advice points to a form below`).toBe(approve);
    if (state === "paused on a shared gateway" && !approve) expect(hint).toContain("Someone who may change this user can let one device in");
    const commands = {
      approve: (await paletteOffers("Let a device sign in")).some((t) => t.endsWith(": Let a device sign in…")),
      unblock: (await paletteOffers("Allow sign-in again")).some((t) => t === "On this screen: Allow sign-in again"),
      reset: (await paletteOffers("Reset password")).some((t) => t === "On this screen: Reset password…"),
      signOut: (await paletteOffers("Sign out everywhere")).some((t) => t.startsWith("On this screen: Sign out everywhere")),
      delete: (await paletteOffers("Delete user")).some((t) => t === "On this screen: Delete user"),
    };
    // A button and its command come and go together: neither is offered without the other.
    expect(commands.approve, `${state}: the palette's 'Let a device sign in…' follows the form`).toBe(approve);
    if (state === "paused on a shared gateway") expect(commands.unblock, `${state}: the palette's 'Allow sign-in again' follows its button`).toBe(unblock);
    expect(commands.delete, "nobody who signed in can be deleted").toBe(false);
    // Deactivating is a change of the account: Active may be unticked only by someone who may change it.
    const details = [...view!.container.querySelectorAll<HTMLButtonElement>('[role="tab"]')].find((b) => b.textContent === "Details")!;
    await act(async () => {
      details.click();
      await new Promise((resolve) => setTimeout(resolve, 0));
    });
    await settle();
    const active = view!.container.querySelector<HTMLInputElement>('aside input[name="isActive"]');
    const after = [...view!.container.querySelectorAll("aside button")].map((b) => b.textContent ?? "");
    return {
      approve,
      unblock: unblock || commands.unblock,
      reset: commands.reset || after.includes("Reset password…"),
      signOut: commands.signOut || after.includes("Sign out everywhere"),
      deactivate: active !== null && !active.disabled,
    };
  }

  const none: Offered = { approve: false, unblock: false, reset: false, signOut: false, deactivate: false };
  const viewers: { who: string; permissions: string[]; user: Record<string, unknown>; expected: (state: HistoryState) => Offered }[] = [
    { who: "a sign-in auditor (identity.signIns.read, no identity.users.update)", permissions: reader, user: target, expected: () => none },
    {
      who: "a password desk (identity.users.resetPassword, no identity.users.update)",
      permissions: [...reader, "identity.users.resetPassword"],
      user: target,
      expected: () => ({ ...none, reset: true }),
    },
    { who: "a user remover (identity.users.delete, no identity.users.update)", permissions: [...reader, "identity.users.delete"], user: target, expected: () => none },
    {
      who: "someone holding every identity permission, on a user whose role grants more than they hold",
      permissions: all,
      user: { ...target, roleIds: ["r-strong"] },
      expected: () => none,
    },
    {
      who: "someone holding every identity permission, on a user the server refuses for them (they also work elsewhere)",
      permissions: all,
      user: { ...target, refused: "identity.userWorksBeyondOwnCompanies" },
      expected: () => none,
    },
    {
      who: "an administrator within their own access (the control)",
      permissions: all,
      user: target,
      expected: (state) => ({ approve: true, unblock: state === "paused on a shared gateway", reset: true, signOut: true, deactivate: true }),
    },
  ];

  for (const state of states)
    for (const viewer of viewers)
      it(`${state}: ${viewer.who} is offered exactly what the server lets them do`, async () => {
        const calls = await openHistory(viewer.permissions, viewer.user, state);
        expect(await offered(state, viewer.permissions)).toEqual(viewer.expected(state));
        // Looking writes nothing.
        expect(calls.filter((c) => c.method !== "GET").map((c) => `${c.method} ${c.url}`)).toEqual([]);
      });
});
