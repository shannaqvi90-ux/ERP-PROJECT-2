import { act } from "react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { mockFetch, render, settle, setInput, type Rendered } from "../../test/render";
import { listReply } from "../../test/lists";
import { App } from "./App";

let view: Rendered | undefined;

beforeEach(() => {
  localStorage.clear();
  window.history.replaceState(null, "", "/");
});
afterEach(() => {
  view?.unmount();
  view = undefined;
});

const admin = {
  authenticated: true,
  user: { id: "u1", email: "admin@alnoor.example", displayName: "Mariam Al Mansoori", language: "en", numerals: "latn" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م" },
  permissions: ["identity.profile.update", "identity.roles.read", "identity.users.read", "tenancy.tenant.read"],
  menu: [
    { key: "identity.users", labelKey: "identity.menu.users", path: "/identity/users", group: "settings" },
    { key: "identity.roles", labelKey: "identity.menu.roles", path: "/identity/roles", group: "settings" },
    { key: "tenancy.tenant", labelKey: "tenancy.menu.tenant", path: "/tenancy/tenant", group: "settings" },
  ],
  expiresAt: "2026-10-03T09:00:00Z",
};

const nobody = { ...admin, user: { ...admin.user, id: "u9", displayName: "Layla Nasser" }, permissions: [], menu: [] };

type Session = typeof admin;

function serve(session: Session, extra?: (method: string, url: string, body: unknown) => { status: number; body?: unknown } | undefined) {
  return mockFetch((method, url, body) => {
    const custom = extra?.(method, url, body);
    if (custom) return custom;
    if (url === "/api/auth/session") return { status: 200, body: session };
    const list = listReply(method, url);
    if (list) return list;
    if (method === "PUT" && url === "/api/identity/me/preferences") return { status: 200, body: { ...session.user, ...(body as object) } };
    if (url === "/api/identity/users/u2") return { status: 200, body: { id: "u2", email: "omar@alnoor.example", displayName: "Omar Haddad", language: "en", isActive: true, roleIds: [], version: 1, lastSignInAt: null, createdAt: "2026-10-01T08:00:00Z" } };
    if (url.startsWith("/api/identity/users")) return { status: 200, body: { items: [{ id: "u2", email: "omar@alnoor.example", displayName: "Omar Haddad", language: "en", isActive: true, roleIds: [], lastSignInAt: null }], total: 1 } };
    if (url.startsWith("/api/identity/roles")) return { status: 200, body: { items: [], total: 0 } };
    if (url.startsWith("/api/tenancy/tenant")) return { status: 200, body: { id: "t1", code: "alnoor", nameEn: "Al Noor", nameAr: "النور", status: "active" } };
    return { status: 404, body: {} };
  });
}

function press(init: KeyboardEventInit & { code: string }, target: EventTarget = document.activeElement ?? document.body) {
  act(() => {
    target.dispatchEvent(new KeyboardEvent("keydown", { bubbles: true, cancelable: true, ...init }));
  });
}

const palette = () => document.querySelector<HTMLElement>('[role="dialog"].palette');
const options = () => [...document.querySelectorAll<HTMLElement>('[role="option"]')].map((o) => o.querySelector(".palette-option-title")!.textContent);

async function openPalette() {
  press({ code: "KeyK", key: "k", ctrlKey: true });
  await settle();
  expect(palette()).not.toBeNull();
  return palette()!.querySelector<HTMLInputElement>('input[role="combobox"]')!;
}

describe("command palette", () => {
  it("opens with Ctrl+K, finds a screen as the user types, and opens it with Enter", async () => {
    serve(admin);
    view = await render(<App language="en" />);
    await settle();
    const input = await openPalette();
    expect(document.activeElement).toBe(input);
    setInput(input, "rol");
    await settle();
    expect(options()[0]).toBe("Roles");
    press({ code: "Enter", key: "Enter" }, input);
    await settle();
    expect(window.location.pathname).toBe("/identity/roles");
    expect(palette()).toBeNull();
    expect(document.querySelector("main h1")!.textContent).toBe("Roles");
    expect(document.querySelector(".breadcrumbs")!.textContent).toContain("Settings");
  });

  it("'>' asks for commands only, '#' for records only, and Tab on a record lists what can be done with it", async () => {
    const calls = serve(admin);
    view = await render(<App language="en" />);
    await settle();
    const input = await openPalette();
    setInput(input, ">");
    await settle();
    expect(options()).toContain("Dark theme");
    setInput(input, ">dark");
    await settle();
    expect(options()).toEqual(["Dark theme"]);
    expect(calls.some((c) => c.url.startsWith("/api/identity/users?search="))).toBe(false);
    expect(options()).not.toContain("Roles");
    setInput(input, "#omar");
    await act(async () => {
      await new Promise((r) => setTimeout(r, 200));
    });
    await settle();
    expect(calls.some((c) => c.url.startsWith("/api/identity/users?search=omar"))).toBe(true);
    expect(options()).toContain("Omar Haddad");
    expect(options()).not.toContain("Roles");
    const index = options().indexOf("Omar Haddad");
    for (let i = 0; i < index; i++) press({ code: "ArrowDown", key: "ArrowDown" }, input);
    press({ code: "Tab", key: "Tab" }, input);
    await settle();
    // Besides opening it and copying its name, what its form and its module offer this user (no
    // password reset or history without those permissions): its e-mail, its files.
    expect(options()).toEqual(["Open Omar Haddad", "Copy the name", "Write an e-mail to Omar Haddad", "Copy the e-mail address", "Show the files"]);
    press({ code: "Tab", key: "Tab", shiftKey: true }, input);
    await act(async () => {
      await new Promise((r) => setTimeout(r, 200));
    });
    await settle();
    expect(input.value).toBe("#omar");
    expect(options()).toContain("Omar Haddad");
  });

  it("finds an English screen by its Arabic name and records through module sources", async () => {
    const calls = serve(admin);
    view = await render(<App language="en" />);
    await settle();
    const input = await openPalette();
    setInput(input, "المستخدمون");
    await settle();
    expect(options()[0]).toBe("Users");
    setInput(input, "omar");
    await act(async () => {
      await new Promise((r) => setTimeout(r, 200));
    });
    await settle();
    expect(calls.some((c) => c.url.startsWith("/api/identity/users?search=omar"))).toBe(true);
    expect(options()).toContain("Omar Haddad");
    const index = options().indexOf("Omar Haddad");
    for (let i = 0; i < index; i++) press({ code: "ArrowDown", key: "ArrowDown" }, input);
    press({ code: "Enter", key: "Enter" }, input);
    await settle();
    // The list narrowed to the record, with the record open.
    expect(window.location.pathname).toBe("/identity/users");
    const address = new URLSearchParams(window.location.search);
    expect(address.get("q")).toBe("omar@alnoor.example");
    expect(address.get("open")).toBe("u2");
    expect(document.querySelector<HTMLInputElement>('input[type="search"]')!.value).toBe("omar@alnoor.example");
    // The picked user's record is open (one Enter from the palette).
    await settle();
    expect(document.querySelector(".list-record")?.textContent).toContain("omar@alnoor.example");
  });

  it("ends a source's records with 'show all matches', which opens the list narrowed to the query", async () => {
    const many = Array.from({ length: 5 }, (_, i) => ({ id: `u${i + 10}`, email: `abdullah${i}@alnoor.example`, displayName: `Abdullah ${i}`, language: "en", isActive: true, roleIds: [], lastSignInAt: null }));
    serve(admin, (method, url) => (method === "GET" && url.startsWith("/api/identity/users?search=") ? { status: 200, body: { items: many, total: 37 } } : undefined));
    view = await render(<App language="en" />);
    await settle();
    const input = await openPalette();
    setInput(input, "abdullah");
    await act(async () => {
      await new Promise((r) => setTimeout(r, 200));
    });
    await settle();
    const all = options();
    expect(all.slice(-1)[0]).toBe("Show all 37 matches for “abdullah”");
    for (let i = 0; i < all.length - 1; i++) press({ code: "ArrowDown", key: "ArrowDown" }, input);
    press({ code: "Enter", key: "Enter" }, input);
    await settle();
    expect(window.location.pathname).toBe("/identity/users");
    expect(new URLSearchParams(window.location.search).get("q")).toBe("abdullah");
  });

  it("finds a role by its English or Arabic name and opens it in the roles list (critic p04 round 4)", async () => {
    const role = { id: "0192aaaa-0000-7000-8000-000000000001", nameEn: "Read-only", nameAr: "قراءة فقط", permissions: ["identity.users.read"], isSystem: false, userCount: 3, version: 1 };
    const calls = serve(admin, (method, url) =>
      method === "GET" && url.startsWith("/api/identity/roles?search=") ? { status: 200, body: { items: [role], total: 1 } } : undefined,
    );
    view = await render(<App language="en" />);
    await settle();
    const input = await openPalette();
    setInput(input, "قراءة");
    await act(async () => {
      await new Promise((r) => setTimeout(r, 200));
    });
    await settle();
    expect(calls.some((c) => c.url.startsWith(`/api/identity/roles?search=${encodeURIComponent("قراءة")}`))).toBe(true);
    // The name in the screen's language, the other language's beside it.
    expect(options()).toContain("Read-only");
    const option = [...document.querySelectorAll<HTMLElement>('[role="option"]')].find((o) => o.querySelector(".palette-option-title")!.textContent === "Read-only")!;
    expect(option.querySelector(".palette-option-subtitle")!.textContent).toBe("قراءة فقط");
    const index = options().indexOf("Read-only");
    for (let i = 0; i < index; i++) press({ code: "ArrowDown", key: "ArrowDown" }, input);
    press({ code: "Enter", key: "Enter" }, input);
    await settle();
    expect(window.location.pathname).toBe(`/identity/roles/${role.id}`);
    expect(new URLSearchParams(window.location.search).get("q")).toBe("Read-only");
    expect(palette()).toBeNull();
  });

  it("never asks the roles, companies or branches sources without their read permissions", async () => {
    const calls = serve({ ...admin, permissions: ["identity.users.read"] });
    view = await render(<App language="en" />);
    await settle();
    const input = await openPalette();
    setInput(input, "aln-dxb");
    await act(async () => {
      await new Promise((r) => setTimeout(r, 200));
    });
    await settle();
    expect(calls.filter((c) => /^\/api\/(identity\/roles|tenancy\/companies|tenancy\/branches)\?/.test(c.url))).toHaveLength(0);
    expect(calls.some((c) => c.url.startsWith("/api/identity/users?search=aln-dxb"))).toBe(true);
  });

  it("finds companies and branches by code and opens the record in its list, in Arabic too", async () => {
    const companyId = "0192aaaa-0000-7000-8000-0000000000c1";
    const branchId = "0192aaaa-0000-7000-8000-0000000000b1";
    const withTenancy = {
      ...admin,
      user: { ...admin.user, language: "ar" },
      permissions: [...admin.permissions, "tenancy.companies.read", "tenancy.branches.read"],
      menu: [
        ...admin.menu,
        { key: "tenancy.companies", labelKey: "tenancy.menu.companies", path: "/tenancy/companies", group: "settings" },
        { key: "tenancy.branches", labelKey: "tenancy.menu.branches", path: "/tenancy/branches", group: "settings" },
      ],
    };
    const calls = serve(withTenancy, (method, url) => {
      if (method !== "GET") return undefined;
      if (url.startsWith("/api/tenancy/companies?search="))
        return { status: 200, body: { items: [{ id: companyId, code: "ALN-DXB", legalNameEn: "Al Noor Trading LLC", legalNameAr: "شركة النور للتجارة ذ.م.م", baseCurrency: "AED", city: "Dubai", emirate: "dubai", branchCount: 2, isActive: true, version: 1 }], total: 1 } };
      if (url.startsWith("/api/tenancy/branches?search="))
        return { status: 200, body: { items: [{ id: branchId, companyId, companyCode: "ALN-DXB", code: "DXB-HQ", nameEn: "Deira head office", nameAr: "المكتب الرئيسي ديرة", city: "Dubai", emirate: "dubai", isActive: true, version: 1 }], total: 1 } };
      return undefined;
    });
    view = await render(<App language="ar" />);
    await settle();
    const input = await openPalette();
    setInput(input, "ALN-DXB");
    await act(async () => {
      await new Promise((r) => setTimeout(r, 200));
    });
    await settle();
    expect(calls.some((c) => c.url.startsWith("/api/tenancy/companies?search=ALN-DXB"))).toBe(true);
    expect(calls.some((c) => c.url.startsWith("/api/tenancy/branches?search=ALN-DXB"))).toBe(true);
    // Arabic names on an Arabic screen; the codes beside them.
    expect(options()).toEqual(expect.arrayContaining(["شركة النور للتجارة ذ.م.م", "المكتب الرئيسي ديرة"]));
    const index = options().indexOf("المكتب الرئيسي ديرة");
    for (let i = 0; i < index; i++) press({ code: "ArrowDown", key: "ArrowDown" }, input);
    press({ code: "Enter", key: "Enter" }, input);
    await settle();
    expect(window.location.pathname).toBe(`/tenancy/branches/${branchId}`);
    expect(new URLSearchParams(window.location.search).get("q")).toBe("DXB-HQ");
  });

  it("offers no 'show all matches' when every match is already shown", async () => {
    serve(admin);
    view = await render(<App language="en" />);
    await settle();
    const input = await openPalette();
    setInput(input, "omar");
    await act(async () => {
      await new Promise((r) => setTimeout(r, 200));
    });
    await settle();
    expect(options()).toContain("Omar Haddad");
    expect(options().some((o) => o?.startsWith("Show all"))).toBe(false);
  });

  it("offers a user with no roles no screens and never asks a record source they may not use", async () => {
    const calls = serve(nobody);
    view = await render(<App language="en" />);
    await settle();
    const input = await openPalette();
    setInput(input, "users");
    await act(async () => {
      await new Promise((r) => setTimeout(r, 200));
    });
    expect(options()).not.toContain("Users");
    expect(calls.filter((c) => c.url.startsWith("/api/identity/users"))).toHaveLength(0);
    setInput(input, "");
    await settle();
    expect(options()).toEqual(expect.arrayContaining(["Home", "Sign out"]));
    expect(options()).not.toContain("Roles");
    expect(document.querySelectorAll("nav.navpane a")).toHaveLength(0);
    // No navigation pane, so none of its commands (critic p04 round 8).
    expect(options()).not.toContain("Move to the navigation pane");
    expect(options()).not.toContain("Show or hide the navigation pane");
  });

  it("gives a user with no screens no navigation commands, keys or menu button", async () => {
    serve(nobody);
    view = await render(<App language="en" />);
    await settle();
    expect(document.querySelector('[aria-controls="navpane"]')).toBeNull();
    const before = document.activeElement;
    press({ code: "KeyM", key: "m", altKey: true });
    press({ code: "KeyB", key: "b", altKey: true });
    await act(async () => {
      await new Promise((r) => setTimeout(r, 10));
    });
    expect(document.activeElement).toBe(before);
    expect(document.querySelector("nav.navpane")!.hasAttribute("hidden")).toBe(true);
    press({ code: "Slash", key: "?", shiftKey: true });
    await settle();
    const rows = [...document.querySelectorAll("[data-shortcut]")].map((r) => r.getAttribute("data-shortcut"));
    expect(rows).toContain("shell.home");
    expect(rows).not.toContain("shell.navigation");
    expect(rows).not.toContain("shell.toggleNavigation");
  });

  it("closes with Escape and gives the focus back", async () => {
    serve(admin);
    view = await render(<App language="en" />);
    await settle();
    const trigger = document.querySelector<HTMLButtonElement>(".palette-trigger")!;
    trigger.focus();
    await act(async () => trigger.click());
    await settle();
    expect(palette()).not.toBeNull();
    press({ code: "Escape", key: "Escape" }, palette()!.querySelector("input")!);
    await settle();
    expect(palette()).toBeNull();
    expect(document.activeElement).toBe(trigger);
  });
});

describe("language and digits", () => {
  it("switches to Arabic in one keystroke, mirrors at once and saves with a request that survives a reload", async () => {
    const calls = serve(admin);
    view = await render(<App language="en" />);
    await settle();
    press({ code: "KeyL", key: "l", altKey: true });
    await settle();
    expect(document.documentElement.dir).toBe("rtl");
    expect(document.documentElement.lang).toBe("ar");
    expect(document.querySelector("nav.navpane")!.textContent).toContain("المستخدمون");
    const put = calls.find((c) => c.method === "PUT")!;
    expect(put).toMatchObject({ url: "/api/identity/me/preferences", body: { language: "ar" }, keepalive: true });
    expect(document.querySelector('[data-testid="announcer"]')).not.toBeNull();
  });

  it("keeps the new language after a reload that happened before the server saved it", async () => {
    // The device switched to Arabic, then the page reloaded before PUT returned: the session
    // still says English.
    localStorage.setItem("erp.pendingPreferences", JSON.stringify({ userId: "u1", changes: { language: "ar" } }));
    const calls = serve(admin);
    view = await render(<App language="en" />);
    await settle();
    await settle();
    expect(document.documentElement.dir).toBe("rtl");
    expect(calls.find((c) => c.method === "PUT")?.body).toEqual({ language: "ar" });
    expect(localStorage.getItem("erp.pendingPreferences")).toBeNull();
  });

  it("does not apply another user's unsaved change", async () => {
    localStorage.setItem("erp.pendingPreferences", JSON.stringify({ userId: "someone-else", changes: { language: "ar" } }));
    const calls = serve(admin);
    view = await render(<App language="en" />);
    await settle();
    expect(document.documentElement.dir).toBe("ltr");
    expect(calls.some((c) => c.method === "PUT")).toBe(false);
  });

  it("signs out with a request that survives closing or reloading the tab at once", async () => {
    const calls = serve(admin, (method, url) => (method === "POST" && url === "/api/auth/sign-out" ? { status: 204 } : undefined));
    view = await render(<App language="en" />);
    await settle();
    const button = document.querySelector<HTMLButtonElement>('button[aria-label="Sign out"]')!;
    act(() => button.click());
    await settle();
    expect(calls.find((c) => c.url === "/api/auth/sign-out")).toMatchObject({ method: "POST", keepalive: true });
  });

  it("shows Arabic-Indic digits on Arabic screens when the user chooses them", async () => {
    window.history.replaceState(null, "", "/identity/users");
    const arabic = { ...admin, user: { ...admin.user, language: "ar", numerals: "arab" } };
    serve(arabic, (_m, url) => (url.startsWith("/api/identity/users") ? { status: 200, body: { items: [], total: 1234 } } : undefined));
    view = await render(<App language="ar" />);
    await act(async () => {
      await new Promise((r) => setTimeout(r, 250));
    });
    await settle();
    expect(document.querySelector(".screen-header")!.textContent).toContain("١٬٢٣٤");
    expect(document.documentElement.dataset.numerals).toBe("arab");
  });

  it("changes digits from the preferences dialog and saves them to the profile", async () => {
    const calls = serve({ ...admin, user: { ...admin.user, language: "ar" } });
    view = await render(<App language="ar" />);
    await settle();
    press({ code: "KeyP", key: "p", altKey: true });
    await settle();
    const dialog = document.querySelector('[role="dialog"].preferences')!;
    const arab = dialog.querySelector<HTMLInputElement>('input[name="numerals"][value="arab"]')!;
    await act(async () => arab.click());
    await settle();
    expect(calls.find((c) => c.method === "PUT")?.body).toEqual({ numerals: "arab" });
    expect(dialog.querySelector(".prefs-sample")!.textContent).toContain("١٬٢٣٤٬٥٦٧٫٨٩");
    expect(dialog.querySelector(".prefs-status")!.textContent).toContain("حُفظ في ملفك الشخصي");
  });
});

describe("preferences without the permission to change the profile", () => {
  const withoutProfile = { ...admin, permissions: admin.permissions.filter((p) => p !== "identity.profile.update") };

  it("switches language and digits on screen, keeps them on this device, and never asks the server to save them", async () => {
    const calls = serve(withoutProfile);
    view = await render(<App language="en" />);
    await settle();
    // Language from the top bar: the screen turns Arabic at once.
    await act(async () => document.querySelector<HTMLButtonElement>("button.lang-toggle")!.click());
    await settle();
    expect(document.documentElement.dir).toBe("rtl");
    expect(localStorage.getItem("erp.language")).toBe("ar");
    // Digits from the preferences dialog: shown, and the dialog says they stay on this device.
    press({ code: "KeyP", key: "p", altKey: true });
    await settle();
    const dialog = document.querySelector('[role="dialog"].preferences')!;
    await act(async () => dialog.querySelector<HTMLInputElement>('input[name="numerals"][value="arab"]')!.click());
    await settle();
    expect(document.documentElement.dataset.numerals).toBe("arab");
    expect(dialog.querySelector(".prefs-status")!.textContent).toBe("حُفظ على هذا الجهاز فقط: أدوارك لا تسمح بتغيير ملفك الشخصي.");
    expect(calls.filter((c) => c.method === "PUT")).toHaveLength(0);
    expect(localStorage.getItem("erp.pendingPreferences")).toBeNull();
  });
});

describe("keyboard and focus", () => {
  it("lists every active shortcut in the help sheet", async () => {
    serve(admin);
    view = await render(<App language="en" />);
    await settle();
    press({ code: "Slash", key: "?", shiftKey: true });
    await settle();
    const rows = [...document.querySelectorAll("[data-shortcut]")].map((r) => r.getAttribute("data-shortcut"));
    expect(rows).toEqual(expect.arrayContaining(["shell.palette", "shell.language", "shell.help", "shell.helpAnywhere", "shell.navigation", "shell.home", "shell.preferences", "shell.toggleNavigation"]));
    for (const row of document.querySelectorAll("[data-shortcut] td:last-child")) expect(row.textContent).not.toMatch(/^shell\./);
  });

  it("lists the record form's keys (save, discard, next and previous record, print, close, the role filter) with no record open, in English and Arabic", async () => {
    for (const language of ["en", "ar"] as const) {
      serve({ ...admin, user: { ...admin.user, language } });
      view = await render(<App language={language} />);
      await settle();
      press({ code: "Slash", key: "?", shiftKey: true });
      await settle();
      const tables = [...document.querySelectorAll<HTMLTableElement>(".shortcut-help table.shortcut-table")];
      const forms = tables.find((t) => t.querySelector("caption")!.textContent === (language === "ar" ? "النماذج" : "Forms"));
      expect(forms, `a forms section (${language})`).toBeTruthy();
      const rows = [...forms!.querySelectorAll("tbody tr")].map((r) => [r.querySelector("td")!.textContent!.trim(), r.querySelector("td:last-child")!.textContent!.trim()]);
      const labels = rows.map((r) => r[1]);
      const expected =
        language === "ar"
          ? ["حفظ السجل (في حقل من سطر واحد)", "حفظ السجل", "تجاهل التغييرات", "السجل التالي", "السجل السابق", "طباعة السجل", "إغلاق السجل؛ يسأل أولًا إن وُجدت تغييرات غير محفوظة", "في سجل المستخدم: الانتقال إلى مرشّح الأدوار"]
          : ["Save the record (in a one-line field)", "Save the record", "Discard the changes", "Next record", "Previous record", "Print the record", "Close the record; asks first when there are unsaved changes", "In a user's record: move to the roles filter"];
      expect(labels).toEqual(expect.arrayContaining(expected));
      const keys = rows.map((r) => r[0]).join(" | ");
      for (const chord of ["Ctrl", "S", "Alt", "Z", "PgDn", "PgUp", "R", "O", "Esc", "Enter"]) expect(keys).toContain(chord);
      // Every key is listed once.
      expect(new Set(rows.map((r) => r.join(" "))).size).toBe(rows.length);
      view.unmount();
      view = undefined;
    }
  });

  it("lists the list grid's own keys in the help sheet, in English and in Arabic", async () => {
    for (const language of ["en", "ar"] as const) {
      serve({ ...admin, user: { ...admin.user, language } });
      view = await render(<App language={language} />);
      await settle();
      press({ code: "Slash", key: "?", shiftKey: true });
      await settle();
      const captions = [...document.querySelectorAll(".shortcut-table caption")].map((c) => c.textContent);
      const lists = [...document.querySelectorAll(".shortcut-table")].find((t) => t.querySelector("caption")!.textContent === (language === "en" ? "In lists" : "في القوائم"));
      expect(lists, `captions: ${captions.join(", ")}`).toBeDefined();
      const keys = [...lists!.querySelectorAll("tr")].map((r) => [...r.querySelectorAll("kbd")].map((k) => k.textContent).join(" "));
      for (const expected of ["↑ ↓", "PgUp PgDn", "Home End", "Enter", "Space", "/", "Esc"]) expect(keys).toContain(expected);
      expect(keys.some((k) => /^(Ctrl|⌘) A$/.test(k))).toBe(true);
      for (const label of lists!.querySelectorAll("td:last-child")) expect(label.textContent).not.toMatch(/^shell\./);
      // The page keys are said in the order they are shown (critic p04 round 11: "PgUp PgDn" read
      // "a page down or up").
      const page = [...lists!.querySelectorAll("tr")].find((r) => [...r.querySelectorAll("kbd")].map((k) => k.textContent).join(" ") === "PgUp PgDn");
      expect(page!.querySelector("td:last-child")!.textContent).toBe(language === "en" ? "Move a page up or down" : "الانتقال صفحة إلى الأعلى أو إلى الأسفل");
      // Printing is on the sheet: the browser's own print key prints the screen as a document.
      const general = [...document.querySelectorAll(".shortcut-table")].find((t) => t.querySelector("caption")!.textContent === (language === "en" ? "General" : "عام"));
      const print = [...general!.querySelectorAll("tr")].find((r) => /^(Ctrl|⌘) P$/.test([...r.querySelectorAll("kbd")].map((k) => k.textContent).join(" ")));
      expect(print, "Ctrl+P on the help sheet").toBeDefined();
      expect(print!.querySelector("td:last-child")!.textContent).toBe(language === "en" ? "Print this screen" : "طباعة هذه الشاشة");
      view.unmount();
      view = undefined;
    }
  });

  it("moves to the navigation with Alt+M and through it with the arrow keys", async () => {
    serve(admin);
    view = await render(<App language="en" />);
    await settle();
    press({ code: "KeyM", key: "m", altKey: true });
    await act(async () => {
      await new Promise((r) => setTimeout(r, 10));
    });
    const links = [...document.querySelectorAll<HTMLAnchorElement>("nav.navpane a")];
    expect(document.activeElement).toBe(links[0]);
    press({ code: "ArrowDown", key: "ArrowDown" });
    expect(document.activeElement).toBe(links[1]);
    press({ code: "End", key: "End" });
    expect(document.activeElement).toBe(links[2]);
    // One Tab stop for the whole pane.
    expect(links.filter((l) => l.tabIndex === 0)).toHaveLength(1);
  });

  it("keeps the focus where it is when the language changes", async () => {
    window.history.replaceState(null, "", "/identity/users");
    serve(admin);
    view = await render(<App language="en" />);
    await settle();
    const search = document.querySelector<HTMLInputElement>('input[type="search"]')!;
    search.focus();
    press({ code: "KeyL", key: "l", altKey: true }, search);
    await settle();
    expect(document.documentElement.dir).toBe("rtl");
    expect(document.activeElement).toBe(search);
  });

  it("hides and shows the navigation pane and remembers it on this device", async () => {
    serve(admin);
    view = await render(<App language="en" />);
    await settle();
    press({ code: "KeyB", key: "b", altKey: true });
    await settle();
    expect(document.querySelector<HTMLElement>("nav.navpane")!.hidden).toBe(true);
    expect(localStorage.getItem("erp.navOpen")).toBe("0");
    const toggle = document.querySelector<HTMLButtonElement>('button[aria-controls="navpane"]')!;
    expect(toggle.getAttribute("aria-expanded")).toBe("false");
  });
});
