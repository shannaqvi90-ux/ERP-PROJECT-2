// Critic's browser walk of contacts, p16 r3. Run from gauntlet/compare (playwright-core there).
import { chromium } from "playwright-core";
import fs from "node:fs";
const BASE = process.env.BASE ?? "http://localhost:21650";
const OUT = "/home/shan/evidence-staging/p16-contacts/r3";
const step = process.argv[2] ?? "en";
const log = [];
const note = (...a) => { const s = a.join(" "); console.log(s); log.push(s); };
const browser = await chromium.launch({ executablePath: "/home/shan/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome" });
const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
const page = await ctx.newPage();
const errors = [];
page.on("pageerror", (e) => errors.push("pageerror " + e.message));
page.on("response", (r) => { if (r.status() >= 500) errors.push(`5xx ${r.status()} ${r.url()}`); });
page.on("console", (m) => { if (m.type() === "error") errors.push("console " + m.text().slice(0, 200)); });
const shot = async (name) => { await page.screenshot({ path: `${OUT}/${name}.jpg`, type: "jpeg", quality: 60 }); note("shot", name); };

async function signIn(email, lang) {
  await page.goto(BASE + "/?domain=alnoor.example");
  await page.evaluate((l) => { localStorage.clear(); localStorage.setItem("erp.language", l); }, lang);
  await page.goto(BASE + "/?domain=alnoor.example");
  await page.locator('input[name="email"]').waitFor();
  await page.keyboard.type(email); await page.keyboard.press("Tab");
  await page.keyboard.type("Demo-Pass-2026"); await page.keyboard.press("Enter");
  await page.locator('nav a[href="/contacts/contacts"]').waitFor({ timeout: 30000 });
}
async function openContacts() {
  await page.locator("body").click({ position: { x: 700, y: 5 } }).catch(() => {});
  await page.keyboard.press("Escape");
  await page.keyboard.press("g"); await page.keyboard.press("o");
  await page.waitForURL(/\/contacts\/contacts/);
  await page.waitForTimeout(800);
}
const text = async (sel) => (await page.locator(sel).first().innerText().catch(() => "<none>")).replace(/\s+/g, " ").slice(0, 400);

try {
  if (step === "en") {
    await signIn("admin@alnoor.example", "en");
    await openContacts();
    note("list focus:", await page.evaluate(() => document.activeElement?.outerHTML.slice(0, 150)));
    note("list header/total:", await text(".list-total, .lst-total, [data-list-total]"));
    await shot("01-contacts-list-en");
    // find the needle by typing
    await page.keyboard.type("Shamma Waleed Al Romaithi");
    await page.waitForTimeout(1500);
    note("rows after search:", await text("table tbody, [role=grid]"));
    await page.keyboard.press("Enter");
    await page.waitForTimeout(1500);
    note("url", page.url());
    note("header:", await text(".record-header"));
    note("form buttons:", (await page.locator(".record-form button, .record-header button, .cmd-bar button, [role=toolbar] button").allInnerTexts()).join(" | ").slice(0, 600));
    await shot("02-contact-open-en");
    note("form text:", (await page.locator(".record-form").innerText()).replace(/\s+/g, " ").slice(0, 1500));
    // new contact by keyboard with duplicate warning
    await page.keyboard.press("Escape");
    await page.waitForTimeout(500);
    await page.keyboard.press("Alt+KeyN");
    await page.waitForTimeout(800);
    note("new focus:", await page.evaluate(() => document.activeElement?.closest("[data-field]")?.getAttribute("data-field")));
    note("code field before save:", await page.locator('[data-field="code"] input').inputValue().catch(() => "<no code field>"));
    await page.keyboard.type("Shamma Waleed Al Romaithi");
    await page.waitForTimeout(1200);
    note("dup warning:", await text(".ct-duplicates"));
    await shot("03-new-contact-duplicate-en");
    const run = Date.now() % 1000000;
    await page.locator('[data-field="nameEn"] input').fill(`Critic Desert Rose Trading ${run} LLC`);
    await page.locator('[data-field="nameAr"] input').fill(`وردة الصحراء للتجارة ${run}`);
    await page.locator('[data-field="mobile"] input').fill("0501234567");
    await page.locator('[data-field="mobile"] input').press("Tab");
    note("mobile normalised:", await page.locator('[data-field="mobile"] input').inputValue());
    // credit limit in USD
    const fields = await page.locator("[data-field]").evaluateAll((els) => els.map((e) => e.getAttribute("data-field")));
    note("fields:", fields.join(","));
    await page.keyboard.press("Control+KeyS");
    await page.waitForTimeout(1500);
    note("after save notice:", await text(".record-form .notice"), "header:", await text(".record-header"));
    note("code after save:", await page.locator('[data-field="code"] input').inputValue().catch(() => "<no code field>"));
    note("url", page.url());
    // archive and restore
    const archive = page.getByRole("button", { name: "Archive" });
    note("archive button count", await archive.count());
    if (await archive.count()) { await archive.first().click(); await page.waitForTimeout(800); note("archived banner:", await text(".ct-archived")); await shot("04-contact-archived-en");
      await page.getByRole("button", { name: "Restore" }).first().click(); await page.waitForTimeout(800); note("after restore banner count", await page.locator(".ct-archived").count()); }
  }
  if (step === "ar") {
    await signIn("admin.ar@alnoor.example", "ar");
    note("dir", await page.locator("html").getAttribute("dir"));
    await openContacts();
    await shot("05-contacts-list-ar");
    await page.keyboard.type("شمة وليد الرميثي");
    await page.waitForTimeout(1500);
    note("rows ar:", await text("table tbody, [role=grid]"));
    await page.keyboard.press("Enter");
    await page.waitForTimeout(1500);
    note("header ar:", await text(".record-header"));
    note("form ar:", (await page.locator(".record-form").innerText()).replace(/\s+/g, " ").slice(0, 1500));
    await shot("06-contact-form-ar");
    await page.keyboard.press("Escape"); await page.waitForTimeout(400);
    await page.keyboard.press("Alt+KeyN"); await page.waitForTimeout(800);
    note("new focus ar:", await page.evaluate(() => document.activeElement?.closest("[data-field]")?.getAttribute("data-field")));
    await page.keyboard.type("شمة وليد الرميثي");
    await page.locator('[data-field="email"] input').fill("shamma.al.romaithi.73519@mail.example");
    await page.waitForTimeout(1500);
    note("dup warning ar:", await text(".ct-duplicates"));
    await shot("07-duplicate-warning-ar");
  }
  if (step === "ar2") {
    await signIn("admin.ar@alnoor.example", "ar");
    await openContacts();
    const imp = page.locator("main button", { hasText: "استيراد" });
    note("import button count", await imp.count());
    if (await imp.count()) { await imp.first().click(); await page.waitForTimeout(1200); note("import screen:", (await page.locator("main, [role=dialog]").first().innerText()).replace(/\s+/g, " ").slice(0, 700)); await shot("08-import-ar"); await page.keyboard.press("Escape"); await page.waitForTimeout(500); }
    await openContacts();
    const cols = page.locator("main button", { hasText: "الأعمدة" });
    if (await cols.count()) { await cols.first().click(); await page.waitForTimeout(800); note("columns ar:", (await page.locator("[role=dialog], .popover, [role=menu]").first().innerText().catch(() => "")).replace(/\s+/g, " ").slice(0, 600)); await page.keyboard.press("Escape"); }
    await page.locator("input.search").first().click();
    await page.keyboard.type("شمة وليد الرميثي"); await page.waitForTimeout(1200); await page.keyboard.press("Enter"); await page.waitForTimeout(1500);
    const tab = page.locator(".record-form [role=tab], .record-form button", { hasText: "حقول مخصصة" });
    if (await tab.count()) { await tab.first().click(); await page.waitForTimeout(500); }
    note("custom fields ar:", (await page.locator(".record-form").innerText()).replace(/\s+/g, " ").match(/حقول مخصصة.{0,300}/g)?.slice(-1)[0] ?? "<none>");
    const clip = page.locator(".record-header button").filter({ hasText: /^\s*\d+\s*$/ });
    note("attachment button count", await clip.count());
    if (await clip.count()) { await clip.first().click(); await page.waitForTimeout(1000); note("attachments panel ar:", (await page.locator("[role=dialog], .attachments, aside").last().innerText()).replace(/\s+/g, " ").slice(0, 400)); await shot("09-attachments-ar"); }
  }
} catch (e) { note("ERROR", e.message.split("\n")[0]); await shot(`err-${step}`); }
note("errors:", JSON.stringify(errors.slice(0, 20)));
fs.writeFileSync(`${OUT}/walk-${step}.txt`, log.join("\n") + "\n");
await browser.close();
