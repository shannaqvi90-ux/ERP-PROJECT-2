import { expect, test, type Page } from "@playwright/test";
import { freshStart, signIn, users } from "./demo";

/**
 * The design system on the real screens (p18-visual-design): the three themes, remembered and
 * following the system until chosen; day-first dates; and no clipped text, in English and Arabic,
 * in every theme. The colours themselves are judged by the web design gate (web/src/design).
 */

const theme = (page: Page) => page.locator("html").getAttribute("data-theme");

/**
 * Shows a look on this visit without saving it to the user (the choice is the user's own and the demo's
 * users are shared by every spec): the switches are used, and the save they send is answered here.
 */
async function showLook(page: Page, language: "en" | "ar", look: { theme?: "light" | "dark" | "hc"; density?: "compact" | "comfortable" }) {
  const names = language === "ar" ? { light: "فاتح", hc: "تباين عالٍ", comfortable: "مريح" } : { light: "Light", hc: "High contrast", comfortable: "Comfortable" };
  await page.route("**/api/identity/me/look", (route) => route.fulfill({ status: 200, contentType: "application/json", body: "{}" }));
  if (look.theme && look.theme !== "dark") await page.getByRole("button", { name: look.theme === "hc" ? names.hc : names.light, exact: true }).click();
  if (look.density === "comfortable") await page.getByRole("button", { name: names.comfortable }).click();
}

/** What may be cut: the cell or control itself, and an element inside it (a cell's text span carries the ellipsis, not the cell). */
const cutSelector = "td, th, td span, th span, [role=gridcell] span, [role=tab], button, a, label, legend, input, select, .section-tab";

/** Controls whose own text is cut off by their box (a button showing "De", a currency showing "AEC"). */
async function clippedControls(page: Page): Promise<string[]> {
  return page.evaluate(() =>
    [...document.querySelectorAll<HTMLElement>("button, .button, input, select, [role=tab], [role=radio], .badge, label")]
      .filter((el) => {
        const box = el.getBoundingClientRect();
        if (box.width === 0 || box.height === 0 || getComputedStyle(el).visibility === "hidden") return false;
        // Text that ends in an ellipsis on purpose carries its full text as a tooltip or a title.
        if (getComputedStyle(el).textOverflow === "ellipsis") return false;
        if (el instanceof HTMLInputElement || el instanceof HTMLSelectElement) return el.scrollWidth > el.clientWidth + 1 && el.value.length > 0 && el.type !== "search";
        return el.scrollWidth > el.clientWidth + 1;
      })
      .map((el) => `${el.tagName.toLowerCase()}.${el.className} "${(el.textContent || (el as HTMLInputElement).value || "").trim().slice(0, 30)}"`),
  );
}

/** Measures the grid on screen: every cell of every row the list drew (at least the first 25) whose text is wider than its box, and whether the
 * last column is past the edge of the list. */
async function measureGrid(page: Page) {
  return page.evaluate(() => {
          const grid = document.querySelector<HTMLElement>("table[role=grid]")!;
          const frame = grid.parentElement!;
          const heads = [...grid.querySelectorAll<HTMLElement>("th[data-column]")];
          const cut: string[] = [];
          const rtl = getComputedStyle(grid).direction === "rtl";
          const rem = Number.parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
          for (const tr of [...grid.querySelectorAll<HTMLElement>("tbody tr.list-row")]) {
            for (const td of tr.querySelectorAll<HTMLElement>("td.list-cell")) {
              for (const el of [td, ...td.querySelectorAll<HTMLElement>("span")]) {
                const box = el.getBoundingClientRect();
                if (box.width === 0 || getComputedStyle(el).visibility === "hidden" || el.closest("[aria-hidden=true]")) continue;
                // A value longer than 40rem (an audit line listing every changed field) is the one thing a column
                // does not make room for: it is cut at its own end and carries its full text as a title (tested below).
                if (el.scrollWidth > el.clientWidth + 1 && el.scrollWidth <= 40 * rem) {
                  cut.push(`${heads[[...tr.children].indexOf(td) - 1]?.dataset.column ?? "?"}: "${(el.textContent ?? "").trim().slice(0, 40)}" needs ${el.scrollWidth}px, has ${el.clientWidth}px (${getComputedStyle(el).direction})`);
                  break;
                }
              }
            }
          }
          // Where the list scrolls sideways, the columns holding room they do not need: a column wider than its header
          // (the label's text, the sort mark and the column menu) and every value of its rows, by more than 16px. Every row the
          // list has drawn counts (at least the first 25; 32 at 900px), as the list sizes its columns for every row it drew:
          // judging by the first 25 alone flagged the audit log's 'fields' and 'record' columns, made wide by row 26 to 32,
          // whenever other specs had written long audit rows (round 27, two workers).
          const textWidth = (el: Element) => {
            const range = document.createRange();
            range.selectNodeContents(el);
            return range.getBoundingClientRect().width;
          };
          const spare: string[] = [];
          if (frame.scrollWidth > frame.clientWidth + 1) {
            heads.forEach((th, i) => {
              const label = th.querySelector<HTMLElement>(".list-sort-label, .list-headlabel");
              const head = th.getBoundingClientRect().width - (label ? label.getBoundingClientRect().width - textWidth(label) : 0);
              let values = 0;
              for (const tr of [...grid.querySelectorAll<HTMLElement>("tbody tr.list-row")]) {
                const td = tr.children[i + 1] as HTMLElement | undefined;
                if (!td) continue;
                const style = getComputedStyle(td);
                values = Math.max(values, textWidth(td) + (Number.parseFloat(style.paddingInlineStart) || 0) + (Number.parseFloat(style.paddingInlineEnd) || 0));
              }
              const width = th.getBoundingClientRect().width;
              const need = Math.max(head, values);
              if (width > need + 16) spare.push(`${th.dataset.column} is ${Math.round(width)}px and needs ${Math.round(need)}px`);
            });
          }
          const last = heads[heads.length - 1]?.getBoundingClientRect();
          const edge = frame.getBoundingClientRect();
          const outside = last ? (rtl ? last.left < edge.left - 1 : last.right > edge.right + 1) : false;
          return { cut: [...new Set(cut)], outside, spare, lastColumn: heads[heads.length - 1]?.dataset.column, frameWidth: Math.round(edge.width), scroll: frame.scrollWidth > frame.clientWidth + 1 };
        });
}

/**
 * Something drawn over the text of a field: a point of the field's text area (its box less its
 * border and padding) where the topmost element is not the field but something inside the field's
 * own wrapper (an icon button, a clear mark). Critic p18 round 7: in Arabic the date field's calendar
 * button sat on the day's first digit in every date field.
 */
async function coveredFields(page: Page): Promise<string[]> {
  return page.evaluate(() => {
    const found: string[] = [];
    for (const field of document.querySelectorAll<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>("input, textarea, select")) {
      if (field instanceof HTMLInputElement && ["checkbox", "radio", "hidden", "range", "color", "file"].includes(field.type)) continue;
      const box = field.getBoundingClientRect();
      const style = getComputedStyle(field);
      if (box.width === 0 || box.height === 0 || style.visibility === "hidden" || field.closest("[aria-hidden=true]")) continue;
      if (box.top < 0 || box.left < 0 || box.bottom > innerHeight || box.right > innerWidth) continue;
      const px = (v: string) => Number.parseFloat(v) || 0;
      const from = box.left + px(style.borderLeftWidth) + px(style.paddingLeft);
      const to = box.right - px(style.borderRightWidth) - px(style.paddingRight);
      const y = box.top + box.height / 2;
      const wrapper = field.parentElement;
      for (let x = from + 1; x < to - 1; x += 3) {
        const hit = document.elementFromPoint(x, y);
        if (!hit || hit === field || !wrapper || !wrapper.contains(hit)) continue;
        const name = field.getAttribute("aria-label") || field.getAttribute("name") || field.closest("label")?.textContent?.trim().slice(0, 30) || field.className;
        found.push(`${location.pathname} ${field.tagName.toLowerCase()} "${name}": ${hit.tagName.toLowerCase()}.${hit.getAttribute("class") ?? ""} drawn over its text at x=${Math.round(x)} (text area ${Math.round(from)}-${Math.round(to)})`);
        break;
      }
    }
    return found;
  });
}

/**
 * Words of an Arabic screen left in English: visible text outside the data (list cells, field values,
 * anything marked translate="no" as a name or a code) with a Latin word of three letters or more and
 * no Arabic letter, and the placeholders, names and titles of the controls. Codes in capitals (AED,
 * TRN), e-mail and web addresses and the product's own name are not words to translate.
 */
async function englishLabels(page: Page): Promise<string[]> {
  return page.evaluate(() => {
    const arabic = /[\u0600-\u06FF]/;
    const word = (text: string) =>
      text
        .replace(/\S+@\S+|https?:\/\/\S+|\b[\w.-]+\.(?:example|com|ae|org|net)\b/g, " ")
        .split(/[^A-Za-z]+/)
        .find((w) => w.length >= 3 && w !== w.toUpperCase() && w !== "Bizora");
    const visible = (el: Element) => {
      const box = el.getBoundingClientRect();
      return box.width > 0 && box.height > 0 && getComputedStyle(el).visibility !== "hidden" && !el.closest("[aria-hidden=true]");
    };
    // Data: list cells, field values, names isolated as typed (bdi), codes and keys, and anything marked as a name
    // (translate="no") or as written in another language (lang="en": the language switch naming English, a name in English).
    const data = "td, [role=gridcell], input, textarea, select, option, code, kbd, bdi, [translate=no], script, style, noscript";
    const otherLanguage = (el: Element) => {
      const marked = el.closest("[lang]");
      return !!marked && marked !== document.documentElement && !marked.getAttribute("lang")!.startsWith("ar");
    };
    const chord = /^(?:(?:Alt|Ctrl|Shift|Meta|Cmd|Option)\+)+\S+$/;
    const found = new Set<string>();
    const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      const text = (node.textContent ?? "").trim();
      const parent = node.parentElement;
      if (!text || !parent || parent.closest(data) || otherLanguage(parent) || !visible(parent) || arabic.test(text) || chord.test(text)) continue;
      const w = word(text);
      if (w) found.add(`${location.pathname} ${parent.tagName.toLowerCase()}${parent.className ? "." + parent.className.toString().split(" ")[0] : ""}: "${text.slice(0, 50)}"`);
    }
    for (const el of document.querySelectorAll<HTMLElement>("[placeholder], [aria-label], [title]")) {
      if (!visible(el) || el.closest("[translate=no]") || otherLanguage(el)) continue;
      for (const attr of ["placeholder", "aria-label", "title"]) {
        const text = el.getAttribute(attr);
        if (!text || arabic.test(text) || chord.test(text.trim())) continue;
        // A title that repeats a value of the data (a cut cell, a name) belongs to the data.
        if (attr === "title" && (el.closest("td, [role=gridcell], input") || el.textContent?.trim() === text.trim())) continue;
        if (word(text)) found.add(`${location.pathname} ${el.tagName.toLowerCase()}[${attr}]: "${text.slice(0, 50)}"`);
      }
    }
    return [...found];
  });
}

/** The navigation's screens (every link in the side bar but home). */
async function navigationPaths(page: Page): Promise<string[]> {
  return page.evaluate(() => [...new Set([...document.querySelectorAll<HTMLAnchorElement>("nav a[href^='/']")].map((a) => a.getAttribute("href")!))].filter((h) => h !== "/"));
}

/** Every tab of the open record's form, one after the other, running the check on each. */
async function eachFormTab(page: Page, check: (where: string) => Promise<void>) {
  const tabs = page.locator(".record-form [role=tab], .record-panel [role=tab]");
  const count = await tabs.count();
  for (let i = 0; i < count; i++) {
    await tabs.nth(i).click();
    await page.waitForTimeout(250);
    await check(`tab ${i + 1}`);
  }
}

test.describe("design system", () => {
  test("is dark (direction G) until a theme is chosen, whatever colour the system prefers, then keeps the choice across a reload", async ({ page }) => {
    await page.emulateMedia({ colorScheme: "light" });
    await freshStart(page, "en");
    expect(await theme(page)).toBe("dark");
    await page.emulateMedia({ colorScheme: "dark" });
    await expect.poll(() => theme(page)).toBe("dark");
    await signIn(page, users.admin);
    await page.getByRole("button", { name: "High contrast" }).click();
    expect(await theme(page)).toBe("hc");
    await page.reload();
    expect(await theme(page)).toBe("hc");
    await page.getByRole("button", { name: "Light", exact: true }).click();
    expect(await theme(page)).toBe("light");
    // The choice is the device's: still light after the system changes.
    await page.emulateMedia({ colorScheme: "dark" });
    expect(await theme(page)).toBe("light");
    // Pressing the chosen theme again hands the choice back to the default (dark).
    await page.getByRole("button", { name: "Light", exact: true }).click();
    await expect.poll(() => theme(page)).toBe("dark");
  });

  test("the density switch changes the row height and is remembered", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.admin);
    const row = async () => Number.parseFloat(await page.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue("--row-h")));
    expect(await row()).toBe(30);
    await page.getByRole("button", { name: "Comfortable" }).click();
    expect(await row()).toBe(40);
    await page.reload();
    await expect.poll(row).toBe(40);
    // The demo's users are shared by every spec: hand the choice back.
    await page.getByRole("button", { name: "Compact" }).click();
    await expect.poll(row).toBe(30);
  });

  test("the look belongs to the user: the next person on the same browser gets their own, or the default", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.admin);
    const row = async () => Number.parseFloat(await page.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue("--row-h")));
    try {
      // Waiting for the save starts before the click: on a quick machine the answer arrives before a later wait begins.
      const saved = page.waitForResponse((r) => r.url().includes("/api/identity/me/look") && r.request().method() === "PUT" && (r.request().postData() ?? "").includes("comfortable"));
      await page.getByRole("button", { name: "Light", exact: true }).click();
      await page.getByRole("button", { name: "Comfortable" }).click();
      expect(await theme(page)).toBe("light");
      await saved;
      await page.getByRole("button", { name: "Sign out" }).click();
      await expect(page.locator('input[name="email"]')).toBeFocused();
      // Somebody else signs in on this browser: the default, not the previous person's choice.
      await signIn(page, users.viewer);
      await expect(page.locator("nav").first()).toBeVisible();
      expect(await theme(page)).toBe("dark");
      expect(await row()).toBe(30);
      await page.getByRole("button", { name: "Sign out" }).click();
      await expect(page.locator('input[name="email"]')).toBeFocused();
      // The first person comes back, on a browser with nothing kept: their choice is on the server.
      await page.evaluate(() => localStorage.clear());
      await page.reload();
      await signIn(page, users.admin);
      await expect(page.locator("nav").first()).toBeVisible();
      expect(await theme(page)).toBe("light");
      expect(await row()).toBe(40);
    } finally {
      // The demo's users are shared by every spec: hand the choices back.
      await page.getByRole("button", { name: "Light", exact: true }).click().catch(() => undefined);
      await page.getByRole("button", { name: "Compact" }).click().catch(() => undefined);
    }
  });

  test("shows every date day first, as dd/mm/yyyy, in the users list and in Arabic", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.admin);
    await page.locator('nav a[href="/identity/users"]').first().click();
    await expect(page.locator("table[role=grid] tbody tr").first()).toBeVisible();
    const cells = await page.locator("table[role=grid] tbody td").allTextContents();
    const dates = cells.filter((c) => /\d{1,2}\/\d{1,2}\/\d{4}/.test(c));
    expect(dates.length).toBeGreaterThan(0);
    for (const d of dates) expect(d).toMatch(/^\d{2}\/\d{2}\/\d{4}/);
    expect(cells.some((c) => /\b[A-Z][a-z]{2} \d{1,2}, \d{4}\b|\b\d{1,2} [A-Z][a-z]{2} \d{4}\b/.test(c))).toBe(false);
  });

  for (const language of ["en", "ar"] as const) {
    for (const mode of ["light", "dark", "hc"] as const) {
      test(`no clipped control on the home, contacts and users screens in ${language}, ${mode}`, async ({ page }) => {
        await freshStart(page, language);
        await signIn(page, language === "ar" ? users.adminArabic : users.admin);
        await expect(page.locator("nav").first()).toBeVisible();
        await showLook(page, language, { theme: mode });
        expect(await theme(page)).toBe(mode);
        expect(await clippedControls(page), "home").toEqual([]);
        for (const path of ["/contacts/contacts", "/identity/users"]) {
          await page.locator(`nav a[href="${path}"]`).first().click();
          await expect(page.locator("table[role=grid] tbody tr").first()).toBeVisible();
          expect(await clippedControls(page), path).toEqual([]);
          await page.locator("table[role=grid] tbody tr").first().click();
          await page.waitForTimeout(300);
          expect(await clippedControls(page), `${path} with a record open`).toEqual([]);
        }
      });
    }
  }

  // Critic p18 round 5: the contacts list cut "Ras Al Khai…" at every width, left Status past the edge of a
  // 1440px screen, and in Arabic cut the START of organisation names (a column forced left to right).
  for (const language of ["en", "ar"] as const) {
    for (const width of [1366, 1440, 1920]) {
      test(`the first 25 contacts show no cut text and the whole width of the list is in view at ${width}px in ${language}`, async ({ page }) => {
        await page.setViewportSize({ width, height: 900 });
        await freshStart(page, language);
        await signIn(page, language === "ar" ? users.adminArabic : users.admin);
        await page.locator('nav a[href="/contacts/contacts"]').first().click();
        const rows = page.locator("table[role=grid] tbody tr.list-row");
        await expect(rows.first()).toBeVisible();
        await expect(rows.nth(10)).toBeVisible();
        await page.waitForTimeout(1500); // columns settle after the measures (each cut value asks for its room once)
        const report = await measureGrid(page);
        expect(report.cut, `cut cells in the first 25 rows at ${width}px (a column must be as wide as its widest value)`).toEqual([]);
        expect(report.outside || report.scroll, `the last column (${report.lastColumn}) is reached without scrolling sideways at ${width}px`).toBe(false);
      });
    }
  }

  // Critic p18 round 6: Document numbering cut "Whole company" in 31 of 44 rows at every width and the users list cut
  // a Roles cell, while the contacts list was checked alone. Every list in the navigation is checked the same way.
  for (const language of ["en", "ar"] as const) {
    for (const width of [1366, 1440, 1920]) {
      test(`every list in the navigation shows no cut text at ${width}px in ${language}`, async ({ page }) => {
        test.setTimeout(240_000);
        await page.setViewportSize({ width, height: 900 });
        await freshStart(page, language);
        await signIn(page, language === "ar" ? users.adminArabic : users.admin);
        await expect(page.locator("nav").first()).toBeVisible();
        const paths = await page.evaluate(() => [...new Set([...document.querySelectorAll<HTMLAnchorElement>("nav a[href^='/']")].map((a) => a.getAttribute("href")!))].filter((h) => h !== "/"));
        expect(paths.length, "the navigation names lists").toBeGreaterThan(3);
        const cutAt: string[] = [];
        const sideways: string[] = [];
        const scrolled: string[] = [];
        let lists = 0;
        for (const path of paths) {
          await page.locator(`nav a[href="${path}"]`).first().click();
          await page.waitForTimeout(300);
          const rows = page.locator("table[role=grid] tbody tr.list-row");
          if (!(await rows.first().isVisible({ timeout: 4000 }).catch(() => false))) continue;
          lists++;
          await page.waitForTimeout(1500); // each cut value asks for its room once, then the columns settle
          // Columns settle after each cut value has asked for its room once: measure again while something is cut.
          let report = await measureGrid(page);
          for (let again = 0; again < 4 && report.cut.length > 0; again++) {
            await page.waitForTimeout(1000);
            report = await measureGrid(page);
          }
          for (const c of report.cut) cutAt.push(`${path}: ${c}`);
          // Critic p18 round 7: at 1366px four Arabic settings lists and two English ones scrolled sideways while a
          // one-digit column held 8rem. The columns give up what they do not need before the list scrolls: a list
          // scrolls sideways only when its headers and values themselves are wider than the frame.
          if ((report.scroll || report.outside) && report.spare.length > 0) sideways.push(`${path}: the list is ${report.frameWidth}px wide and scrolls sideways while ${report.spare.join("; ")}`);
          if (report.scroll || report.outside) scrolled.push(path);
        }
        expect(lists, "lists measured").toBeGreaterThan(3);
        expect(cutAt, `cut cells in the first 25 rows of every list at ${width}px (a column must be as wide as its widest value)`).toEqual([]);
        expect(sideways, `lists that scroll sideways at ${width}px while a column holds room it does not need`).toEqual([]);
        // The settings lists of the critic's 1366px sweep fit their frame outright in both languages.
        expect(scrolled.filter((p) => ["/tenancy/companies", "/tenancy/branches", "/numbering/sequences", "/currency/currencies", "/currency/rates"].includes(p)), `settings lists that scroll sideways at ${width}px`).toEqual([]);
      });
    }
  }

  for (const language of ["en", "ar"] as const) {
    for (const density of ["compact", "comfortable"] as const) {
      test(`text cut with an ellipsis always carries its full text as a title, in ${language}, ${density} (list cells, tabs, placeholders, form values)`, async ({ page }) => {
        await freshStart(page, language);
        await signIn(page, language === "ar" ? users.adminArabic : users.admin);
        await expect(page.locator("nav").first()).toBeVisible();
        await showLook(page, language, { density });
        // A cut cell is titled when the person points at it (nothing writes to the page by itself): point at
        // every cut element in turn and require the title.
        const cutWithoutTitle = async () => {
          const spots = await page.evaluate((selector) =>
            [...document.querySelectorAll<HTMLElement>(selector)]
              .map((el, i) => ({ el, i }))
              .filter(({ el }) => {
                const box = el.getBoundingClientRect();
                if (box.width === 0 || box.height === 0 || getComputedStyle(el).visibility === "hidden" || el.closest("[aria-hidden=true]")) return false;
                return el.scrollWidth > el.clientWidth + 1 && !el.title && !el.closest("[title]");
              })
              .map(({ el, i }) => {
                const box = el.getBoundingClientRect();
                return { i, x: box.x + Math.min(box.width / 2, 20), y: box.y + box.height / 2, label: `${el.tagName.toLowerCase()}.${el.className} "${(el.textContent || (el as HTMLInputElement).value || "").trim().slice(0, 30)}"` };
              }),
            cutSelector,
          );
          const missing: string[] = [];
          for (const spot of spots) {
            await page.mouse.move(spot.x, spot.y);
            const titled = await page.evaluate(
              ({ i, selector }) => {
                const el = document.querySelectorAll<HTMLElement>(selector)[i];
                return !!el && (!!el.title || !!el.closest("[title]"));
              },
              { i: spot.i, selector: cutSelector },
            );
            if (!titled) missing.push(spot.label);
          }
          return missing;
        };
        await page.locator('nav a[href="/contacts/contacts"]').first().click();
        await expect(page.locator("table[role=grid] tbody tr").first()).toBeVisible();
        await page.waitForTimeout(400);
        expect(await cutWithoutTitle(), "contacts list").toEqual([]);
        await page.locator("table[role=grid] tbody tr").first().click();
        await page.waitForTimeout(500);
        expect(await cutWithoutTitle(), "contacts list with a record open").toEqual([]);
        // The settings lists show codes in their own cut spans, the Arabic ones most (the first screenful of each).
        for (const path of ["/tenancy/companies", "/tenancy/branches", "/numbering/sequences"]) {
          await page.goto(path);
          await expect(page.locator("table[role=grid] tbody tr").first()).toBeVisible();
          await page.waitForTimeout(400);
          expect(await cutWithoutTitle(), path).toEqual([]);
        }
        // Column widths can be changed: the edge of each header, and Wider in the column menu.
        expect(await page.locator(".list-resizer").count()).toBeGreaterThan(0);
      });
    }
  }


  // Critic p18 round 7: in Arabic the kernel date field's calendar button was drawn over the day's first digit
  // (the rate form, every list's date-range filter, form dates). Every field of every screen, of an open record
  // (each of its tabs), of a new record and of a date column's filter is checked, in both languages.
  for (const language of ["ar", "en"] as const) {
    test(`no icon is drawn over the text of a field on any screen, record, new record or date filter, in ${language}`, async ({ page }) => {
      test.setTimeout(300_000);
      await page.setViewportSize({ width: 1440, height: 900 });
      await freshStart(page, language);
      await signIn(page, language === "ar" ? users.adminArabic : users.admin);
      await expect(page.locator("nav").first()).toBeVisible();
      const covered: string[] = [];
      const check = async (where: string) => { for (const c of await coveredFields(page)) covered.push(`${where}: ${c}`); };
      let dateFields = 0;
      const countDates = async () => { dateFields += await page.locator(".date-input input:visible").count(); };
      for (const path of await navigationPaths(page)) {
        await page.locator(`nav a[href="${path}"]`).first().click();
        await page.waitForTimeout(400);
        await check(path);
        const rows = page.locator("table[role=grid] tbody tr.list-row");
        if (!(await rows.first().isVisible({ timeout: 3000 }).catch(() => false))) continue;
        // A date column's filter: its two date fields.
        const heads = page.locator("table[role=grid] th[data-column]");
        for (let i = 0, n = await heads.count(); i < n; i++) {
          const menu = heads.nth(i).locator(".list-colmenu");
          if (!(await menu.count())) continue;
          await menu.click();
          const filter = page.locator(".list-menuitem").filter({ hasText: language === "ar" ? "تصفية" : "Filter" }).first();
          if (await filter.isVisible().catch(() => false)) {
            await filter.click();
            await page.waitForTimeout(200);
            if (await page.locator(".list-range .date-input").first().isVisible().catch(() => false)) {
              await page.locator(".list-range .date-input input").first().fill(language === "ar" ? "24/12/2026" : "24/12/2026");
              await countDates();
              await check(`${path} date filter`);
              await page.keyboard.press("Escape");
              break;
            }
          }
          await page.keyboard.press("Escape");
        }
        await rows.first().click();
        await page.waitForTimeout(600);
        await countDates();
        await check(`${path} record`);
        await eachFormTab(page, async (tab) => { await countDates(); await check(`${path} record ${tab}`); });
        await page.keyboard.press("Escape");
        await page.waitForTimeout(200);
      }
      // A new exchange rate: its date field is filled with today's date.
      await page.goto("/currency/rates");
      await expect(page.locator("table[role=grid] tbody tr").first()).toBeVisible();
      await page.keyboard.press("Alt+n");
      await page.waitForTimeout(600);
      await countDates();
      await check("/currency/rates new rate");
      expect(dateFields, "date fields seen (the rate form and the date filters at least)").toBeGreaterThan(1);
      expect(covered, "fields with something drawn over their text").toEqual([]);
    });
  }

  // The lead's promo recording (serial-27d): in Arabic the contact panel's tabs were in English. Every screen of
  // the navigation, the record each list opens (every tab of it) and the palette are read for words left in English.
  test("in Arabic no label, tab, heading, placeholder or button on any screen or open record is left in English", async ({ page }) => {
    test.setTimeout(300_000);
    await page.setViewportSize({ width: 1440, height: 900 });
    await freshStart(page, "ar");
    await signIn(page, users.adminArabic);
    await expect(page.locator("nav").first()).toBeVisible();
    const english: string[] = [];
    const check = async (where: string) => { for (const e of await englishLabels(page)) english.push(`${where}: ${e}`); };
    await check("home");
    let records = 0;
    for (const path of await navigationPaths(page)) {
      await page.locator(`nav a[href="${path}"]`).first().click();
      await page.waitForTimeout(500);
      await check(path);
      const rows = page.locator("table[role=grid] tbody tr.list-row");
      if (!(await rows.first().isVisible({ timeout: 3000 }).catch(() => false))) continue;
      await rows.first().click();
      await page.waitForTimeout(700);
      records++;
      await check(`${path} record`);
      await eachFormTab(page, (tab) => check(`${path} record ${tab}`));
      await page.keyboard.press("Escape");
      await page.waitForTimeout(200);
    }
    expect(records, "records opened").toBeGreaterThan(3);
    expect([...new Set(english)], "words left in English on Arabic screens").toEqual([]);
  });

  test("every control of a form is reachable by Tab: the section tabs and the calendar button are not skipped", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.admin);
    await page.locator('nav a[href="/tenancy/companies"]').first().click();
    await expect(page.locator("table[role=grid] tbody tr").first()).toBeVisible();
    await page.locator("table[role=grid] tbody tr").first().click();
    await expect(page.locator(".record-form")).toBeVisible();
    const skipped = await page.evaluate(() => [...document.querySelectorAll<HTMLElement>(".section-tab, .date-picker-button")].filter((el) => el.tabIndex < 0).length);
    expect(skipped).toBe(0);
  });

  test("the home screen counts what waits for the user and leads to it", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.admin);
    await expect(page.locator(".home-summary")).toBeVisible();
    await expect(page.locator(".home-card").first()).toBeVisible();
    await page.locator(".home-figure-link").first().click();
    await expect(page.locator("table[role=grid]")).toBeVisible();
  });

  test("the palette opens on every screen from the top bar field and the key", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.admin);
    await expect(page.getByRole("heading", { name: /Welcome/ })).toBeVisible();
    for (const path of ["/", "/contacts/contacts", "/identity/users"]) {
      if (path !== "/") await page.locator(`nav a[href="${path}"]`).first().click();
      await page.keyboard.press("Control+K");
      await expect(page.getByRole("combobox"), `Ctrl+K on ${path}`).toBeFocused();
      await page.keyboard.press("Escape");
      await expect(page.getByRole("combobox")).toHaveCount(0);
      await page.locator(".palette-trigger").click();
      await expect(page.getByRole("combobox")).toBeVisible();
      await page.keyboard.press("Escape");
    }
  });

  // Direction G's palette finds records and acts on them (critic p18 rounds 3 to 8: Tab offered only
  // Open and Copy the name). On the real demo: Tab on a contact lists what its form and its module
  // offer this user, in English and Arabic; choosing one opens the record and does it there.
  for (const language of ["en", "ar"] as const) {
    test(`Ctrl K finds a contact and Tab acts on it: its history opens with the contact (${language})`, async ({ page }) => {
      await freshStart(page, language);
      await signIn(page, language === "ar" ? users.adminArabic : users.admin);
      await expect(page.locator("nav").first()).toBeVisible();
      const reply = await page.request.get("/api/contacts/contacts?take=1");
      expect(reply.ok()).toBe(true);
      const contact = ((await reply.json()) as { items: { id: string; code: string; nameEn: string; nameAr: string; email: string | null; isActive: boolean }[] }).items[0]!;
      const name = language === "ar" ? contact.nameAr || contact.nameEn : contact.nameEn || contact.nameAr;
      await page.keyboard.press("Control+K");
      await page.getByRole("combobox").fill(`#${contact.code}`);
      const option = page.locator(".palette [role=option]", { has: page.locator(".palette-option-title", { hasText: name }) }).first();
      await expect(option).toBeVisible();
      await option.hover();
      await page.keyboard.press("Tab");
      const titles = page.locator(".palette [role=option] .palette-option-title");
      const t = language === "ar"
        ? { history: "عرض سجل التغييرات", files: "عرض الملفات", archive: `أرشفة ${name}`, email: `مراسلة ${name} بالبريد الإلكتروني`, open: `فتح ${name}` }
        : { history: "Show the history of changes", files: "Show the files", archive: `Archive ${name}`, email: `Write an e-mail to ${name}`, open: `Open ${name}` };
      await expect(titles.first()).toHaveText(t.open);
      const offered = await titles.allTextContents();
      expect(offered).toEqual(expect.arrayContaining([t.history, t.files, ...(contact.isActive ? [t.archive] : []), ...(contact.email ? [t.email] : [])]));
      expect(offered.length, "more than Open and Copy the name").toBeGreaterThan(4);
      await page.getByRole("combobox").fill(language === "ar" ? "سجل التغييرات" : "history");
      await expect(page.locator(".palette [role=option][aria-selected=true] .palette-option-title")).toHaveText(t.history);
      await page.keyboard.press("Enter");
      await expect(page).toHaveURL(new RegExp(`/contacts/contacts/${contact.id}`));
      await expect(page.locator('[data-record-panel="audit.history"]')).toHaveAttribute("aria-pressed", "true");
    });
  }

  test("Tab on a contact offers someone who may only read nothing that changes it", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.viewer);
    await expect(page.locator("nav").first()).toBeVisible();
    const contact = ((await (await page.request.get("/api/contacts/contacts?take=1")).json()) as { items: { code: string; nameEn: string }[] }).items[0]!;
    await page.keyboard.press("Control+K");
    await page.getByRole("combobox").fill(`#${contact.code}`);
    const option = page.locator(".palette [role=option]", { has: page.locator(".palette-option-title", { hasText: contact.nameEn }) }).first();
    await expect(option).toBeVisible();
    await option.hover();
    await page.keyboard.press("Tab");
    await expect(page.locator(".palette [role=option] .palette-option-title").first()).toHaveText(`Open ${contact.nameEn}`);
    const offered = await page.locator(".palette [role=option] .palette-option-title").allTextContents();
    expect(offered.filter((title) => /Archive|Restore|Delete|Reset|Sign .* out/.test(title))).toEqual([]);
  });

  test("forms draw no browser drop-down: the Arabic exchange-rate form and the contact form use the product's own, with Arabic currency names", async ({ page }) => {
    await freshStart(page, "ar");
    await signIn(page, users.adminArabic);
    await page.locator('nav a[href="/currency/rates"]').first().click();
    await expect(page.locator("table[role=grid]")).toBeVisible();
    await page.keyboard.press("Alt+N");
    await expect(page.locator(".record-form")).toBeVisible();
    const native = (where: string) => page.evaluate((w) => [...document.querySelectorAll<HTMLSelectElement>(".record-form select")].filter((s) => !s.classList.contains("search-select-native") && s.getBoundingClientRect().width > 2).map((s) => `${w}: ${s.name}`), where);
    expect(await native("rate")).toEqual([]);
    // The currency's choices are named in Arabic on Arabic screens (critic p18 round 8: "VND · Dong").
    await page.locator('.record-form input[role=combobox]').first().click();
    const choices = await page.locator(".search-select-options [role=option]").allTextContents();
    expect(choices.length).toBeGreaterThan(3);
    expect(choices.filter((c) => /·\s*[A-Za-z]{3,}/.test(c)), "currency names left in English").toEqual([]);
    await page.keyboard.press("Escape");
    await page.locator('nav a[href="/contacts/contacts"]').first().click();
    await page.locator("table[role=grid] tbody tr.list-row").first().click();
    await expect(page.locator(".record-form")).toBeVisible();
    expect(await native("contact")).toEqual([]);
  });

  test("Arabic fits at 1366: the contacts search and the top bar's palette field show their whole text", async ({ page }) => {
    await page.setViewportSize({ width: 1366, height: 768 });
    await freshStart(page, "ar");
    await signIn(page, users.adminArabic);
    await page.locator('nav a[href="/contacts/contacts"]').first().click();
    await expect(page.locator("table[role=grid]")).toBeVisible();
    const cut = await page.evaluate(() => {
      const found: string[] = [];
      const trigger = document.querySelector<HTMLElement>(".palette-trigger-text");
      if (trigger && trigger.scrollWidth > trigger.clientWidth + 1) found.push(`palette field: ${trigger.scrollWidth} > ${trigger.clientWidth}`);
      const canvas = document.createElement("canvas").getContext("2d")!;
      for (const input of document.querySelectorAll<HTMLInputElement>("main input[type=search], main .list-search input")) {
        if (!input.placeholder) continue;
        const style = getComputedStyle(input);
        canvas.font = `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
        const room = input.clientWidth - parseFloat(style.paddingInlineStart) - parseFloat(style.paddingInlineEnd);
        const need = canvas.measureText(input.placeholder).width;
        if (need > room + 1) found.push(`search placeholder: ${Math.round(need)} > ${Math.round(room)}`);
      }
      return found;
    });
    expect(cut).toEqual([]);
  });

  test("the home line counts the kinds of work waiting, each listed once in Do these first", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.admin);
    await expect(page.locator(".home-summary")).toBeVisible();
    await expect(page.locator(".home-figure-count .skeleton")).toHaveCount(0);
    const summary = (await page.locator(".home-summary").textContent()) ?? "";
    const waiting = await page.locator(".home-figure[data-attention]").count();
    if (waiting === 0) expect(summary).toContain("Nothing is waiting");
    else {
      expect(summary).toBe(`${waiting} ${waiting === 1 ? "thing needs" : "things need"} you today`);
      await expect(page.locator(".home-first-item")).toHaveCount(waiting);
    }
  });

  // Critic p18 round 9: at 1366x900 in English the users list was laid out 16px wider than its frame (the
  // width of the vertical scroll bar) and the frame cut a long Roles cell with no ellipsis, while it fitted at
  // 1366x768 and in Arabic: the fit depended on the rows on show. The list fits its frame whatever rows are
  // on show: a user's roles show the roles that fit whole and count the others, titled with every role.
  for (const language of ["en", "ar"] as const) {
    for (const [width, height] of [[1366, 900], [1366, 768], [1280, 900]] as const) {
      test(`the users list fits its frame at ${width}x${height} in ${language}: no sideways scroll, nothing cut, roles whole or counted`, async ({ page }) => {
        await page.setViewportSize({ width, height });
        await freshStart(page, language);
        await signIn(page, language === "ar" ? users.adminArabic : users.admin);
        await page.locator('nav a[href="/identity/users"]').first().click();
        const rows = page.locator("table[role=grid] tbody tr.list-row");
        await expect(rows.nth(10)).toBeVisible();
        await page.waitForTimeout(1500);
        const report = await measureGrid(page);
        expect(report.cut, `cut cells in the users list at ${width}x${height}`).toEqual([]);
        expect(report.scroll || report.outside, `the users list scrolls sideways at ${width}x${height} (its last column is ${report.lastColumn})`).toBe(false);
        // Scrolled down a screenful the rows on show change, and the list still fits.
        await page.locator("table[role=grid]").focus();
        await page.keyboard.press("PageDown");
        await page.keyboard.press("PageDown");
        await page.waitForTimeout(800);
        const below = await measureGrid(page);
        expect(below.scroll || below.outside, `the users list scrolls sideways after two pages down at ${width}x${height}`).toBe(false);
        const counted = await page.evaluate(() =>
          [...document.querySelectorAll<HTMLElement>(".list-values")]
            .filter((v) => v.querySelector(".list-values-more"))
            .map((v) => ({ shown: v.querySelector(".list-values-text")!.firstChild?.textContent ?? "", title: v.title, label: v.querySelector(".list-values-more")!.getAttribute("aria-label") ?? "" })),
        );
        for (const c of counted) {
          expect(c.title.startsWith(c.shown), `a counted roles cell is titled with every role: "${c.shown}" / "${c.title}"`).toBe(true);
          expect(c.title.length).toBeGreaterThan(c.shown.length);
          expect(c.label.length, "the count names the roles it stands for").toBeGreaterThan(3);
        }
      });
    }
  }

  // Critic p18 round 9: Ctrl K named users in English on Arabic screens, and every action on them with it.
  test("Ctrl K names a user in Arabic on Arabic screens, as the users list does", async ({ page }) => {
    await freshStart(page, "ar");
    await signIn(page, users.adminArabic);
    await expect(page.locator("nav").first()).toBeVisible();
    const reply = await page.request.get("/api/identity/users?take=200");
    expect(reply.ok()).toBe(true);
    const named = ((await reply.json()) as { items: { email: string; displayName: string; displayNameAr?: string | null }[] }).items.find((u) => u.displayNameAr && u.displayNameAr !== u.displayName);
    expect(named, "a demo user with an Arabic name").toBeTruthy();
    await page.keyboard.press("Control+K");
    await page.getByRole("combobox").fill(named!.email);
    const titles = page.locator(".palette [role=option] .palette-option-title");
    await expect(titles.filter({ hasText: named!.displayNameAr! }).first()).toBeVisible();
    expect(await titles.filter({ hasText: named!.displayName }).count(), "the English name is not the title").toBe(0);
  });

  // Critic p18 round 9: after "Add a rate for US Dollar" from Ctrl K the focus stayed on the page.
  test("Add a rate from Ctrl K opens the new rate with the currency chosen and the focus in the rate", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.admin);
    await expect(page.locator("nav").first()).toBeVisible();
    await page.keyboard.press("Control+K");
    await page.getByRole("combobox").fill("US Dollar");
    const option = page.locator(".palette [role=option]", { has: page.locator(".palette-option-title", { hasText: "US Dollar" }) }).first();
    await expect(option).toBeVisible();
    await option.hover();
    await page.keyboard.press("Tab");
    await page.getByRole("combobox").fill("add a rate");
    await expect(page.locator(".palette [role=option][aria-selected=true] .palette-option-title")).toHaveText("Add a rate for US Dollar");
    await page.keyboard.press("Enter");
    await expect(page.locator(".record-form")).toBeVisible();
    await expect(page.locator('.record-form [data-field="rate"] input')).toBeFocused();
    await page.keyboard.type("3.6725");
    await expect(page.locator('.record-form [data-field="rate"] input')).toHaveValue(/3[.,]6725/);
  });

  // Critic p18 round 9: five browser drop-downs were left (the list filter's Condition, the user form's
  // company and role and "Starts work in", the branch line's Emirate). Every one is the product's own.
  test("no browser drop-down is left: the list filter's condition, a user's company roles and the branch line's emirate", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, users.admin);
    const native = () => page.evaluate(() => [...document.querySelectorAll<HTMLSelectElement>("main select")].filter((s) => !s.classList.contains("search-select-native") && s.getBoundingClientRect().width > 2).map((s) => s.name || s.getAttribute("aria-label") || "select"));
    await page.locator('nav a[href="/identity/users"]').first().click();
    await expect(page.locator("table[role=grid] tbody tr.list-row").first()).toBeVisible();
    await page.getByRole("button", { name: "Options for the column E-mail" }).click();
    await page.getByRole("menuitem", { name: "Filter…" }).click();
    await expect(page.locator(".list-filter")).toBeVisible();
    expect(await native(), "the list filter").toEqual([]);
    await expect(page.locator(".list-filter input[role=combobox]")).toBeVisible();
    await page.keyboard.press("Escape");
    await page.locator("table[role=grid] tbody tr.list-row").first().click();
    await expect(page.locator('select[name="companyRoleCompany"], select[name="defaultCompany"]').first()).toBeAttached();
    expect(await native(), "the user form").toEqual([]);
    await page.locator('nav a[href="/tenancy/companies"]').first().click();
    await page.locator("table[role=grid] tbody tr.list-row").first().click();
    await expect(page.locator('select[name="branchEmirate"]')).toBeAttached();
    expect(await native(), "the company form's branch line").toEqual([]);
  });
});

