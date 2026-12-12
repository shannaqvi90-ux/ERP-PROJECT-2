import { expect, test, type Page } from "@playwright/test";
import { checkAccessibility, expectFocusRing } from "./a11y";
import { freshStart, signIn, users, seeded } from "./demo";

const navigation = (page: Page, name = "Main navigation") => page.getByRole("navigation", { name });

async function setPreferences(page: Page, body: { language?: "en" | "ar"; numerals?: "latn" | "arab" }) {
  const response = await page.request.put("/api/identity/me/preferences", { data: body, headers: { "X-Erp-Request": "1" } });
  expect(response.ok()).toBe(true);
}

test.describe("app shell", () => {
  test("a fresh visit, with or without a stale session cookie, logs no error and no failed request", async ({ page, context }) => {
    const errors: string[] = [];
    page.on("console", (m) => m.type() === "error" && errors.push(m.text()));
    page.on("pageerror", (e) => errors.push(e.message));
    page.on("response", (r) => r.status() >= 400 && errors.push(`${r.status()} ${r.url()}`));
    await page.goto("/");
    await expect(page.locator('input[name="email"]')).toBeFocused();
    await context.addCookies([{ name: "erp_session", value: "A".repeat(43), url: page.url() }]);
    await page.goto("/");
    await expect(page.locator('input[name="email"]')).toBeFocused();
    expect(errors).toEqual([]);
  });

  test("the printed-at and printed-by stamp of a screen shows on paper only, never on screen", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.viewer);
    await navigation(page).getByRole("link", { name: "Users" }).click();
    await expect(page.locator("table tbody tr").first()).toBeVisible();
    const stamp = page.locator(".print-document-screen .print-footer");
    await expect(stamp).toHaveCount(1);
    await expect(stamp).toBeHidden();
    await page.emulateMedia({ media: "print" });
    await expect(stamp).toBeVisible();
    await expect(stamp).toContainText("Printed");
    await page.emulateMedia({ media: "screen" });
    await expect(stamp).toBeHidden();
  });

  test("nothing marked for paper shows on screen, in English or Arabic: not the letterhead, not the footer", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.viewer);
    await navigation(page).getByRole("link", { name: "Users" }).click();
    await expect(page.locator("table tbody tr").first()).toBeVisible();
    for (const language of ["en", "ar"]) {
      if (language === "ar") {
        await page.keyboard.press("Alt+l");
        await expect(page.locator("html")).toHaveAttribute("lang", "ar");
      }
      const paperOnly = page.locator(".print-only");
      expect(await paperOnly.count()).toBeGreaterThanOrEqual(2);
      const shown = await paperOnly.evaluateAll((nodes) => nodes.filter((n) => getComputedStyle(n).display !== "none" || (n as HTMLElement).offsetHeight > 0).map((n) => n.className));
      expect(shown, `paper-only parts shown on screen (${language})`).toEqual([]);
      await page.emulateMedia({ media: "print" });
      await expect(page.locator(".print-screen-head")).toBeVisible();
      await expect(page.locator(".print-document-screen .print-footer")).toBeVisible();
      await page.emulateMedia({ media: "screen" });
    }
    // Restore the viewer's language for the tests that follow.
    await page.keyboard.press("Alt+l");
    await expect(page.locator("html")).toHaveAttribute("lang", "en");
  });

  test("the tab's title names the screen, and follows the language at once", async ({ page }) => {
    await freshStart(page, "en");
    await expect(page).toHaveTitle("Sign in · ERP");
    await signIn(page, users.viewer);
    await expect(navigation(page)).toBeVisible();
    await expect(page).toHaveTitle("Home · ERP");
    await navigation(page).getByRole("link", { name: "Users" }).click();
    await expect(page).toHaveTitle("Users · ERP");
    await page.keyboard.press("Alt+l");
    await expect(page.locator("html")).toHaveAttribute("lang", "ar");
    await expect(page).toHaveTitle("المستخدمون · نظام تخطيط الموارد");
    await page.keyboard.press("Alt+h");
    await expect(page).toHaveTitle("الرئيسية · نظام تخطيط الموارد");
    await page.keyboard.press("Alt+l");
    await expect(page).toHaveTitle("Home · ERP");
  });

  test("switch to Arabic in one click on a working screen: everything mirrors at once, records stay, and it survives an immediate reload", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.viewer);
    await navigation(page).getByRole("link", { name: "Users" }).click();
    await expect(page.locator("table tbody tr").first()).toBeVisible();
    try {
      const started = Date.now();
      await page.getByRole("button", { name: "العربية" }).click();
      await expect(page.locator("html")).toHaveAttribute("dir", "rtl");
      await expect(page.getByRole("heading", { name: "المستخدمون" })).toBeVisible();
      await expect(page.locator("table thead")).toContainText("البريد الإلكتروني");
      console.log(`switch to Arabic on the users list: ${Date.now() - started} ms`);
      await expect(page.locator("table tbody tr").first()).toBeVisible();
      // Mirrored layout: the navigation pane moves to the right of the screen, the brand to the
      // right end of the top bar, and direction-implying icons flip.
      const nav = (await navigation(page, "التنقل الرئيسي").boundingBox())!;
      const main = (await page.locator("main").boundingBox())!;
      expect(nav.x).toBeGreaterThan(main.x);
      const flipped = await page.locator(".breadcrumbs .icon-directional").first().evaluate((el) => getComputedStyle(el).transform);
      expect(flipped).toContain("matrix(-1");
      // Reload straight away, before the preference request may have returned.
      await page.reload();
      await expect(page.locator("html")).toHaveAttribute("dir", "rtl");
      await expect(page.getByRole("heading", { name: "المستخدمون" })).toBeVisible();
      await expect
        .poll(async () => (await (await page.request.get("/api/auth/session")).json()).user.language)
        .toBe("ar");
    } finally {
      await setPreferences(page, { language: "en" });
    }
  });

  test("Alt+L on the users list with one's own record open: the own row and the record say Arabic at once, not after a reload", async ({ page }) => {
    // Critic p04 round 10: the own row's Language cell still said English (in Arabic) 7 s after the
    // switch, until a reload, and the open record kept the old language and version.
    await freshStart(page, "en");
    await signIn(page, users.admin);
    await expect(page.locator("main h1")).toBeVisible();
    await setPreferences(page, { language: "en" });
    const me = (await (await page.request.get("/api/auth/session")).json()).user as { id: string; email: string };
    try {
      await page.goto(`/identity/users/${me.id}?q=${encodeURIComponent(me.email)}`);
      const ownRow = page.locator("main .list-row", { hasText: me.email });
      await expect(ownRow).toContainText("English");
      const languageField = page.locator('aside.list-record [data-field="language"] select');
      await expect(languageField).toHaveValue("en");
      await page.keyboard.press("Alt+l");
      await expect(page.locator("html")).toHaveAttribute("lang", "ar");
      await expect(ownRow).toContainText("العربية", { timeout: 3000 });
      await expect(ownRow).not.toContainText("الإنجليزية");
      await expect(languageField).toHaveValue("ar", { timeout: 3000 });
      // Nothing of the user's own to save: the record shows the change as the record's, not theirs.
      await expect(page.locator("aside.list-record .record-dirty")).toHaveCount(0);
    } finally {
      await setPreferences(page, { language: "en" });
    }
  });

  test("keyboard only: the palette reaches any screen, Alt+M walks the navigation, ? lists every shortcut", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.admin);
    await expect(page.getByRole("heading", { name: /Welcome/ })).toBeVisible();
    const started = Date.now();
    await page.keyboard.press("Control+K");
    await expect(page.getByRole("combobox")).toBeFocused();
    await page.keyboard.type("rol");
    await expect(page.getByRole("option").first()).toContainText("Roles");
    await page.keyboard.press("Enter");
    await expect(page.locator("main h1")).toHaveText("Roles");
    console.log(`palette to the Roles screen: ${Date.now() - started} ms, 3 steps, 6 keystrokes`);
    await expect(page).toHaveURL(/\/identity\/roles$/);
    await expect(page.getByRole("navigation", { name: "Breadcrumb" })).toContainText("Settings");

    await page.keyboard.press("Alt+M");
    await expect(navigation(page).getByRole("link", { name: "Roles" })).toBeFocused();
    await expectFocusRing(page, "navigation entry");
    await page.keyboard.press("ArrowDown");
    await expect(navigation(page).getByRole("link", { name: "Company access" })).toBeFocused();
    await page.keyboard.press("ArrowDown");
    await expect(navigation(page).getByRole("link", { name: "Companies" })).toBeFocused();
    await page.keyboard.press("ArrowDown");
    await expect(navigation(page).getByRole("link", { name: "Branches" })).toBeFocused();
    await page.keyboard.press("ArrowDown");
    await expect(navigation(page).getByRole("link", { name: "Currencies" })).toBeFocused();
    await page.keyboard.press("ArrowDown");
    await expect(navigation(page).getByRole("link", { name: "Exchange rates" })).toBeFocused();
    await page.keyboard.press("ArrowDown");
    await expect(navigation(page).getByRole("link", { name: "Document numbering" })).toBeFocused();
    await page.keyboard.press("ArrowDown");
    await expect(navigation(page).getByRole("link", { name: "Approval rules" })).toBeFocused();
    await page.keyboard.press("ArrowDown");
    await expect(navigation(page).getByRole("link", { name: "Stand-ins" })).toBeFocused();
    await page.keyboard.press("ArrowDown");
    await expect(navigation(page).getByRole("link", { name: "Custom fields" })).toBeFocused();
    await page.keyboard.press("ArrowDown");
    await expect(navigation(page).getByRole("link", { name: "Background jobs" })).toBeFocused();
    await page.keyboard.press("ArrowDown");
    await expect(navigation(page).getByRole("link", { name: "Job schedules" })).toBeFocused();
    await page.keyboard.press("ArrowDown");
    await expect(navigation(page).getByRole("link", { name: "Sent e-mail" })).toBeFocused();
    await page.keyboard.press("ArrowDown");
    await expect(navigation(page).getByRole("link", { name: "Workspace" })).toBeFocused();
    await page.keyboard.press("Enter");
    await expect(page.locator("main h1")).toHaveText("Workspace");

    await page.keyboard.press("Alt+H");
    await expect(page.getByRole("heading", { name: /Welcome/ })).toBeVisible();

    await page.keyboard.press("Shift+?");
    const help = page.getByRole("dialog", { name: "Keyboard shortcuts" });
    await expect(help).toBeVisible();
    for (const action of ["Open the command palette", "Switch language", "Move to the navigation pane", "Go to the home screen", "Open my preferences"]) {
      await expect(help).toContainText(action);
    }
    await page.keyboard.press("Escape");
    await expect(help).toHaveCount(0);
  });

  test("shortcuts work with an Arabic keyboard layout (matched by key position)", async ({ page }) => {
    await freshStart(page, "ar");
    await signIn(page, users.adminArabic);
    await expect(page.getByRole("heading", { name: /مرحبًا/ })).toBeVisible();
    // Ctrl and the key that types "ن" on an Arabic layout (the K position).
    await page.evaluate(() => window.dispatchEvent(new KeyboardEvent("keydown", { key: "ن", code: "KeyK", ctrlKey: true, bubbles: true, cancelable: true })));
    await expect(page.getByRole("combobox")).toBeFocused();
    await page.keyboard.type("الادوار");
    await expect(page.getByRole("option").first()).toContainText("الأدوار");
    await page.keyboard.press("Enter");
    await expect(page.locator("main h1")).toHaveText("الأدوار");
  });

  test("the palette finds a record and opens it", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.admin);
    await expect(page.getByRole("heading", { name: /Welcome/ })).toBeVisible();
    await page.keyboard.press("Control+K");
    await page.keyboard.type("viewer@alnoor");
    const option = page.getByRole("option", { name: /Omar Haddad/ });
    await expect(option).toBeVisible();
    await option.click();
    // The users list narrowed to the record, with the record open in its details panel.
    await expect(page).toHaveURL(/\/identity\/users\/[0-9a-f-]{36}\?q=viewer%40alnoor\.example$/);
    // The list's own rows: the record panel holds tables of its own (the user's passkeys, round 9).
    await expect(page.locator("table.list-grid tbody tr")).toHaveCount(1);
    await expect(page.locator("table.list-grid tbody tr").first()).toContainText(seeded.viewer);
    await expect(page.getByRole("region", { name: "Details" })).toContainText(seeded.viewer);
  });

  test("the palette opens a role by its Arabic name, and a company and a branch by code (keyboard only)", async ({ page }) => {
    await freshStart(page, "ar");
    await signIn(page, users.adminArabic);
    await expect(page.locator("main h1")).toBeVisible();
    const palette = page.locator('[role="dialog"].palette');
    // The record under its source's heading (the company's code also offers "work in" lines).
    const pick = async (query: string, source: string, name: RegExp) => {
      await page.keyboard.press("Control+K");
      await expect(palette).toBeVisible();
      await page.keyboard.type(query);
      const option = palette.getByRole("group", { name: source, exact: true }).getByRole("option", { name }).first();
      await expect(option).toBeVisible();
      for (let i = 0; i < 20 && (await option.getAttribute("aria-selected")) !== "true"; i++) await page.keyboard.press("ArrowDown");
      await expect(option).toHaveAttribute("aria-selected", "true");
      await page.keyboard.press("Enter");
      await expect(palette).toBeHidden();
    };
    // A role, by its Arabic name: the roles list narrowed to it, the role open beside it.
    await pick("قراءة فقط", "الأدوار", /^قراءة فقط/);
    await expect(page).toHaveURL(/\/identity\/roles\/[0-9a-f-]{36}\?q=/);
    await expect(page.locator("main h1")).toHaveText("الأدوار");
    await expect(page.locator('input[name="nameAr"]')).toHaveValue("قراءة فقط");
    // A company, by its code: the Arabic legal name, the code beside it.
    await pick("ALN-DXB", "الشركات", /شركة النور للتجارة/);
    await expect(page).toHaveURL(/\/tenancy\/companies\/[0-9a-f-]{36}\?q=ALN-DXB$/);
    await expect(page.locator(".list-row")).toHaveCount(1);
    await expect(page.locator(".list-row").first()).toContainText("ALN-DXB");
    await expect(page.locator('input[name="code"]')).toHaveValue("ALN-DXB");
    // A branch, by its code.
    await pick("DEIRA-HQ", "الفروع", /المكتب الرئيسي - ديرة/);
    await expect(page).toHaveURL(/\/tenancy\/branches\/[0-9a-f-]{36}\?q=DEIRA-HQ$/);
    await expect(page.locator(".list-row")).toHaveCount(1);
    await expect(page.locator(".list-row").first()).toContainText("DEIRA-HQ");
    await expect(page.locator('input[name="code"]')).toHaveValue("DEIRA-HQ");
  });

  test("the palette leads from a few record matches to the list of every match", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.admin);
    await expect(page.getByRole("heading", { name: /Welcome/ })).toBeVisible();
    await page.keyboard.press("Control+K");
    await page.keyboard.type("alnoor");
    // The users' entry (contacts whose e-mail holds the word have their own, under Contacts).
    const all = page.getByRole("group", { name: "Users", exact: true }).getByRole("option", { name: /^Show all [\d,]+ matches for “alnoor”$/ });
    await expect(all).toBeVisible();
    // Keyboard only: the entry is the last of the users' results (Up from the first wraps to it).
    for (let i = 0; i < 20 && (await all.getAttribute("aria-selected")) !== "true"; i++) await page.keyboard.press("ArrowUp");
    await expect(all).toHaveAttribute("aria-selected", "true");
    await page.keyboard.press("Enter");
    await expect(page).toHaveURL(/\/identity\/users\?q=alnoor$/);
    await expect(page.locator('input[type="search"]')).toHaveValue("alnoor");
    await expect(page.locator("table tbody tr").nth(5)).toBeVisible();
  });

  for (const language of ["en", "ar"] as const) {
    test(`at phone width nothing is wider than the window (${language})`, async ({ page }) => {
      await page.setViewportSize({ width: 390, height: 844 });
      await freshStart(page, language);
      await signIn(page, language === "ar" ? users.adminArabic : users.admin);
      await expect(page.locator("main h1")).toBeVisible();
      const overflow = () => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
      expect(await overflow(), "home scrolls sideways").toBeLessThanOrEqual(0);
      // The navigation pane starts closed on a phone; the menu button lays it over the screen,
      // and opening a screen puts it away.
      const pane = page.locator("nav.navpane");
      await expect(pane).toBeHidden();
      await page.locator(".topbar button[aria-controls='navpane']").click();
      await expect(pane).toBeVisible();
      expect(await overflow(), "open navigation scrolls sideways").toBeLessThanOrEqual(0);
      await pane.getByRole("link").first().click();
      await expect(pane).toBeHidden();
      await expect(page.locator("main h1")).toBeVisible();
      expect(await overflow(), "a screen scrolls sideways").toBeLessThanOrEqual(0);
    });
  }

  // Laptop widths, with users who may work in several companies (the top bar then carries the
  // working company and its quick switches): the shell is exactly the window's width, the top bar
  // stays one line, and every control at its end is whole and in view.
  for (const language of ["en", "ar"] as const) {
    test(`at laptop widths the top bar fits the window (${language})`, async ({ page }) => {
      await freshStart(page, language);
      await signIn(page, language === "ar" ? users.adminArabic : users.admin);
      await expect(page.locator("html")).toHaveAttribute("lang", language);
      for (const width of [1024, 1280, 1366]) {
        await page.setViewportSize({ width, height: 768 });
        await expect(page.locator("main h1")).toBeVisible();
        await expect(page.locator(".workplace-chip").first()).toBeAttached();
        const layout = await page.evaluate(() => {
          const bar = document.querySelector(".topbar")!.getBoundingClientRect();
          const end = [...document.querySelectorAll(".topbar-end > *")].map((e) => e.getBoundingClientRect());
          return {
            overflow: document.documentElement.scrollWidth - document.documentElement.clientWidth,
            barHeight: Math.round(bar.height),
            endInView: end.every((r) => r.left >= 0 && r.right <= window.innerWidth && r.height <= bar.height),
          };
        });
        expect(layout.overflow, `${width} px scrolls sideways`).toBeLessThanOrEqual(0);
        expect(layout.barHeight, `${width} px: the top bar wrapped`).toBe(44);
        expect(layout.endInView, `${width} px: a control at the top bar's end is cut or out of view`).toBe(true);
      }
    });
  }

  test("the palette starts a module's actions by typing: New user from anywhere, the screen's own commands first", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.admin);
    await expect(page.getByRole("heading", { name: /Welcome/ })).toBeVisible();
    const palette = page.locator('[role="dialog"].palette');
    // From home, keyboard only: Ctrl+K, "new user", Enter opens an empty new user, e-mail focused.
    const started = Date.now();
    await page.keyboard.press("Control+K");
    await page.keyboard.type("new user");
    await expect(palette.getByRole("option").first()).toHaveText(/^New user/);
    await page.keyboard.press("Enter");
    await expect(page).toHaveURL(/\/identity\/users\/new$/);
    await expect(page.locator('input[name="email"]')).toBeFocused();
    console.log(`palette to a new user from home: ${Date.now() - started} ms, 3 steps, 10 keystrokes`);
    // The Arabic words find it too, and so does a word it does not contain ("invite").
    await page.keyboard.press("Control+K");
    await page.keyboard.type("invite");
    await expect(palette.getByRole("option").first()).toHaveText(/^New user/);
    await page.keyboard.press("Escape");
    // On the users screen, its own commands come first: "export" is the list's Print or export.
    await page.keyboard.press("Control+K");
    await page.keyboard.type("export");
    const first = palette.getByRole("group").first();
    await expect(first).toHaveAttribute("aria-label", "On this screen");
    await expect(first.getByRole("option").first()).toHaveText(/^Print or export the list/);
    await page.keyboard.press("Enter");
    await expect(palette).toBeHidden();
    await expect(page.getByRole("menu")).toBeVisible();
    await expect(page.getByRole("menuitem").first()).toBeFocused();
    await page.keyboard.press("Escape");
    // From another screen: a company's New, through the companies screen's own command.
    await page.keyboard.press("Alt+H");
    await page.keyboard.press("Control+K");
    await page.keyboard.type("new company");
    await expect(palette.getByRole("option").first()).toHaveText(/^New company/);
    await page.keyboard.press("Enter");
    await expect(page).toHaveURL(/\/tenancy\/companies\/new$/);
    await expect(page.locator(".status-notice")).toHaveCount(0);
  });

  test("the palette offers a reader none of the actions that write, and the lists a reader may print", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.viewer);
    await expect(page.getByRole("heading", { name: /Welcome/ })).toBeVisible();
    const palette = page.locator('[role="dialog"].palette');
    for (const query of ["new user", "new role", "new company", "new branch"]) {
      await page.keyboard.press("Control+K");
      await page.keyboard.type(query);
      await expect(palette).toBeVisible();
      // Record sources answer as the user types; then nothing offered starts a new record.
      await page.waitForTimeout(300);
      const titles = await palette.locator(".palette-option-title").allTextContents();
      expect(titles.filter((t) => /^New /.test(t)), query).toEqual([]);
      await page.keyboard.press("Escape");
    }
    await page.keyboard.press("Control+K");
    await page.keyboard.type("export users");
    await expect(palette.getByRole("option").first()).toHaveText(/^Print or export the users list/);
    await page.keyboard.press("Enter");
    await expect(page).toHaveURL(/\/identity\/users$/);
    await expect(page.getByRole("menu")).toBeVisible();
  });

  test("the navigation pane comes back as it was when a phone-width window turns wide again", async ({ page }) => {
    await page.setViewportSize({ width: 1366, height: 800 });
    await freshStart(page, "ar");
    await signIn(page, users.adminArabic);
    await expect(page.locator(".app")).toHaveAttribute("data-nav", "open");
    await page.setViewportSize({ width: 390, height: 800 });
    await expect(page.locator(".app")).toHaveAttribute("data-nav", "closed");
    // Opening a screen at phone width puts the pane away; that is not the desktop's choice.
    await page.keyboard.press("Control+K");
    await page.keyboard.type("users");
    await page.keyboard.press("Enter");
    await expect(page.locator("main h1")).toHaveText("المستخدمون");
    await page.setViewportSize({ width: 1366, height: 800 });
    await expect(page.locator(".app")).toHaveAttribute("data-nav", "open");
    await expect(navigation(page, "التنقل الرئيسي")).toBeVisible();
    // The New user button holds its words at phone width in Arabic (critic p04 round 7).
    await page.setViewportSize({ width: 390, height: 800 });
    const button = page.getByRole("button", { name: "مستخدم جديد" });
    const fits = await button.evaluate((el) => el.scrollHeight <= el.clientHeight + 1 && el.scrollWidth <= el.clientWidth + 1);
    expect(fits).toBe(true);
  });

  test("the palette offers a user with no roles nothing they cannot open", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.noAccess);
    await expect(page.getByRole("heading", { name: /Welcome/ })).toBeVisible();
    await page.keyboard.press("Control+K");
    await page.keyboard.type("users");
    await expect(page.getByText("Nothing matches “users”.")).toBeVisible();
    await expect(page.getByRole("option")).toHaveCount(0);
    await page.keyboard.press("Escape");
    await page.keyboard.press("Control+K");
    const offered = await page.getByRole("option").allTextContents();
    expect(offered.join(" ")).not.toMatch(/Users|Roles|Workspace/);
  });

  test("Arabic-Indic digits are a per-user choice that follows the user", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.viewer);
    await expect(page.getByRole("heading", { name: /Welcome/ })).toBeVisible();
    try {
      await page.keyboard.press("Alt+P");
      const dialog = page.getByRole("dialog");
      await expect(dialog).toHaveAccessibleName("Preferences");
      await dialog.getByLabel("العربية").check();
      await expect(dialog).toHaveAccessibleName("التفضيلات");
      await dialog.getByLabel("هندية (٠١٢٣)").check();
      await expect(dialog.getByRole("status")).toContainText("حُفظ في ملفك الشخصي");
      await page.keyboard.press("Escape");
      await navigation(page, "التنقل الرئيسي").getByRole("link", { name: "المستخدمون" }).click();
      await expect(page.locator(".screen-header .muted")).toHaveText(/^[٠-٩٬]+ مستخدم/);
      // A new sign-in, on a device that never saw the choice, brings it back.
      await page.getByRole("button", { name: "تسجيل الخروج" }).click();
      // The sign-in screen shows only once the server has ended the session.
      await expect(page.locator('input[name="email"]')).toBeVisible();
      await page.evaluate(() => localStorage.clear());
      await page.goto("/");
      await signIn(page, users.viewer);
      await expect(page.getByRole("heading", { name: /مرحبًا/ })).toBeVisible();
      await navigation(page, "التنقل الرئيسي").getByRole("link", { name: "المستخدمون" }).click();
      await expect(page.locator(".screen-header .muted")).toHaveText(/^[٠-٩٬]+ مستخدم/);
    } finally {
      await setPreferences(page, { language: "en", numerals: "latn" });
    }
  });

  test("printing shows the screen's content with a letterhead and none of the app's chrome", async ({ page }) => {
    await freshStart(page, "ar");
    await signIn(page, users.adminArabic);
    await navigation(page, "التنقل الرئيسي").getByRole("link", { name: "الأدوار" }).click();
    await expect(page.locator("table tbody tr").first()).toBeVisible();
    await page.emulateMedia({ media: "print" });
    await expect(page.locator(".topbar")).toBeHidden();
    await expect(page.locator(".navpane")).toBeHidden();
    await expect(page.locator(".statusbar")).toBeHidden();
    await expect(page.locator(".print-screen-head")).toBeVisible();
    await expect(page.locator(".print-screen-head")).toContainText("شركة النور للتجارة ذ.م.م");
    // The screen prints through the print layout base: letterhead with the screen's name, footer.
    await expect(page.locator(".print-document .print-title")).toHaveText("الأدوار");
    await expect(page.locator(".print-document .print-footer")).toBeVisible();
    await expect(page.locator(".print-document .print-footer")).toContainText("طبعه");
    await expect(page.locator("main h1")).toHaveText("الأدوار");
    expect(await page.evaluate(() => getComputedStyle(document.querySelector("main")!).direction)).toBe("rtl");
    await page.emulateMedia({ media: "screen" });
  });

  test("a printed list screen is a document: no buttons, menus, selection boxes, sort marks or key hints", async ({ page }) => {
    await freshStart(page, "ar");
    await signIn(page, users.adminArabic);
    await navigation(page, "التنقل الرئيسي").getByRole("link", { name: "المستخدمون" }).click();
    await expect(page.locator("table tbody tr").first()).toBeVisible();
    // A sorted column, so a sort mark exists on screen.
    await expect(page.locator("main .list-statusbar")).toBeVisible();
    await page.emulateMedia({ media: "print" });
    try {
      const visible = await page.evaluate(() => {
        const shown = (el: Element) => {
          const box = (el as HTMLElement).getBoundingClientRect();
          return getComputedStyle(el).display !== "none" && getComputedStyle(el).visibility !== "hidden" && box.width > 0 && box.height > 0;
        };
        const main = document.querySelector("main")!;
        return {
          buttons: [...main.querySelectorAll("button")].filter((b) => shown(b) && !b.classList.contains("list-sort")).map((b) => b.textContent?.trim() || b.getAttribute("aria-label")),
          checkboxes: [...main.querySelectorAll('input[type="checkbox"]')].filter(shown).length,
          sortMarks: [...main.querySelectorAll(".list-sort-mark")].filter(shown).length,
          hints: [...main.querySelectorAll(".list-statusbar")].filter(shown).length,
          headings: [...main.querySelectorAll<HTMLElement>("thead th")].filter(shown).map((th) => th.innerText.trim()).filter(Boolean),
        };
      });
      expect(visible.buttons).toEqual([]);
      expect(visible.checkboxes).toBe(0);
      expect(visible.sortMarks).toBe(0);
      expect(visible.hints).toBe(0);
      // The column titles still print, as plain headings, in Arabic.
      expect(visible.headings).toEqual(expect.arrayContaining(["الاسم", "البريد الإلكتروني"]));
      await expect(page.locator(".print-document .print-title")).toHaveText("المستخدمون");
      // The printout says it holds only the rows on screen, of how many (critic p04 round 3).
      await expect(page.locator(".list-print-scope")).toBeVisible();
      await expect(page.locator(".list-print-scope")).toContainText("من أصل");
      // The users list is printable: the note points at the report path that prints every row.
      await expect(page.locator(".list-print-scope")).toContainText("طباعة أو تصدير");
    } finally {
      await page.emulateMedia({ media: "screen" });
    }
  });

  for (const [width, height] of [[1366, 768], [1280, 720], [1920, 1080]] as const) {
    test(`the status line stays in view on every screen and the page never scrolls (${width}x${height})`, async ({ page }) => {
      await page.setViewportSize({ width, height });
      await freshStart(page, "en");
      await signIn(page, users.admin);
      await expect(page.locator("main h1")).toBeVisible();
      const links = await navigation(page).locator("a").evaluateAll((as) => as.map((a) => a.getAttribute("href")!));
      const problems: string[] = [];
      for (const href of ["/", ...links]) {
        if (href !== "/") await navigation(page).locator(`a[href="${href}"]`).click();
        await expect(page.locator("main h1").first()).toBeVisible();
        await page.waitForLoadState("networkidle").catch(() => undefined);
        const layout = await page.evaluate(() => ({
          statusBottom: document.querySelector("footer.statusbar")!.getBoundingClientRect().bottom,
          statusTop: document.querySelector("footer.statusbar")!.getBoundingClientRect().top,
          scrollHeight: document.documentElement.scrollHeight,
          innerHeight: window.innerHeight,
        }));
        if (layout.statusBottom > layout.innerHeight + 0.5 || layout.statusTop < 0) problems.push(`${href}: status line at ${layout.statusTop}-${layout.statusBottom} in a ${layout.innerHeight} px window`);
        if (layout.scrollHeight > layout.innerHeight) problems.push(`${href}: the page is ${layout.scrollHeight - layout.innerHeight} px taller than the window`);
      }
      expect(problems).toEqual([]);
    });
  }

  test("Arabic text renders in the bundled Arabic font on screen and in print, whatever the device has", async ({ page }) => {
    await freshStart(page, "ar");
    await signIn(page, users.adminArabic);
    await navigation(page, "التنقل الرئيسي").getByRole("link", { name: "المستخدمون" }).click();
    await expect(page.locator("main h1")).toHaveText("المستخدمون");
    await page.evaluate(() => document.fonts.ready);
    const platformFonts = async () => {
      const cdp = await page.context().newCDPSession(page);
      await cdp.send("DOM.enable");
      await cdp.send("CSS.enable");
      const { root } = await cdp.send("DOM.getDocument", { depth: -1 });
      const { nodeId } = await cdp.send("DOM.querySelector", { nodeId: root.nodeId, selector: "main h1" });
      const { fonts } = await cdp.send("CSS.getPlatformFontsForNode", { nodeId });
      await cdp.detach();
      return fonts.map((f) => f.familyName);
    };
    expect(await platformFonts()).toContain("Readex Pro");
    await page.emulateMedia({ media: "print" });
    try {
      expect(await platformFonts()).toContain("Readex Pro");
    } finally {
      await page.emulateMedia({ media: "screen" });
    }
    // Latin text keeps the system font: the bundled font covers Arabic only.
    const latin = await page.evaluate(() => [...document.fonts].filter((f) => f.family.includes("Noto Sans Arabic Variable")).map((f) => f.unicodeRange));
    expect(latin.every((range) => !/U\+0?0?(00|20)-/i.test(range))).toBe(true);
  });

  test("every list screen draws each row on one line: every cell inside its row and no line of its own, in English and Arabic, on screen and on paper", async ({ page }) => {
    // Round-4 critic: rows with an empty cell ("not signed in yet", no roles) looked shifted. The
    // print layout base gave every table cell in a wrapped screen its own padding and bottom line,
    // and the field height made checkboxes 30 px tall, so cells overflowed the 28 px row.
    await freshStart(page, "en");
    await signIn(page, users.admin);
    await expect(page.locator("main h1")).toBeVisible();
    // Starts in English whatever the administrator's stored language is, and leaves it so.
    await setPreferences(page, { language: "en" });
    await page.reload();
    await expect(navigation(page)).toBeVisible();
    const problems: string[] = [];
    try {
      for (const language of ["en", "ar"] as const) {
        if (language === "ar") {
          await page.keyboard.press("Alt+l");
          await expect(page.locator("html")).toHaveAttribute("lang", "ar");
        }
        const nav = navigation(page, language === "ar" ? "التنقل الرئيسي" : "Main navigation");
        const links = await nav.locator("a").evaluateAll((as) => as.map((a) => a.getAttribute("href")!));
        let listsChecked = 0;
        for (const href of links) {
          await nav.locator(`a[href="${href}"]`).click();
          await expect(page.locator("main h1")).toBeVisible();
          if ((await page.locator("main .list-grid").count()) === 0) continue;
          await expect(page.locator("main .list-row").first()).toBeVisible();
          for (const media of ["screen", "print"] as const) {
            await page.emulateMedia({ media });
            const found = await page.locator("main .list-header, main .list-row").evaluateAll((rows) => {
              const out: string[] = [];
              for (const row of rows) {
                const r = row.getBoundingClientRect();
                for (const cell of Array.from(row.children)) {
                  const c = cell.getBoundingClientRect();
                  const style = getComputedStyle(cell);
                  const what = `${row.className.split(" ")[0]} "${(row.textContent ?? "").slice(0, 24)}" cell ${(cell as HTMLElement).className}`;
                  if (c.top < r.top - 0.5 || c.bottom > r.bottom + 0.5) out.push(`${what}: ${c.top.toFixed(1)}-${c.bottom.toFixed(1)} outside the row ${r.top.toFixed(1)}-${r.bottom.toFixed(1)}`);
                  if (parseFloat(style.borderBlockEndWidth) > 0 || parseFloat(style.borderBlockStartWidth) > 0) out.push(`${what}: a line of its own`);
                }
              }
              return out;
            });
            problems.push(...found.slice(0, 5).map((p) => `${href} (${language}, ${media}): ${p}`));
          }
          await page.emulateMedia({ media: "screen" });
          listsChecked++;
        }
        expect(listsChecked, `list screens checked (${language})`).toBeGreaterThanOrEqual(5);
      }
    } finally {
      await page.emulateMedia({ media: "screen" });
      await setPreferences(page, { language: "en" });
    }
    expect(problems).toEqual([]);
  });

  for (const language of ["en", "ar"] as const) {
    test(`every shell screen and dialog meets the accessibility basics (${language})`, async ({ page }) => {
      await freshStart(page, language);
      let checked = await checkAccessibility(page, `sign-in (${language})`);
      await page.keyboard.press("Tab");
      await expectFocusRing(page, "sign-in, after Tab");
      await page.keyboard.press("Shift+Tab");
      await signIn(page, language === "ar" ? users.adminArabic : users.admin);
      await expect(page.locator("main h1")).toBeVisible();
      checked += await checkAccessibility(page, `home (${language})`);
      const links = await navigation(page, language === "ar" ? "التنقل الرئيسي" : "Main navigation").locator("a").evaluateAll((as) => as.map((a) => a.getAttribute("href")!));
      for (const href of links) {
        await navigation(page, language === "ar" ? "التنقل الرئيسي" : "Main navigation").locator(`a[href="${href}"]`).click();
        await expect(page.locator("main table tbody tr, main dl dd").first()).toBeVisible();
        checked += await checkAccessibility(page, `${href} (${language})`);
      }
      await page.keyboard.press("Control+K");
      // The palette's own box (screens such as the workspace settings have selects too).
      await expect(page.getByRole("dialog").getByRole("combobox")).toBeFocused();
      checked += await checkAccessibility(page, `command palette (${language})`);
      await page.keyboard.press("Escape");
      await page.keyboard.press("Control+/");
      await expect(page.getByRole("dialog")).toBeVisible();
      checked += await checkAccessibility(page, `shortcut help (${language})`);
      await page.keyboard.press("Escape");
      await page.keyboard.press("Alt+P");
      await expect(page.getByRole("dialog")).toBeVisible();
      checked += await checkAccessibility(page, `preferences (${language})`);
      await page.keyboard.press("Escape");
      expect(checked).toBeGreaterThan(100);
    });
  }
});
