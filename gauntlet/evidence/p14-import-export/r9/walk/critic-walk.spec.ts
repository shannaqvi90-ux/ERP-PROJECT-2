import { expect, test, type Page } from "@playwright/test";
import * as fs from "fs";
const OUT = "/home/shan/evidence-staging/p14-import-export/r9";
const PW = "Demo-Pass-2026";
const log = (lang: string, s: string) => fs.appendFileSync(`${OUT}/walk-${lang}.out`, s + "\n");
async function start(page: Page, lang: "en" | "ar", email: string) {
  await page.goto("/");
  await page.evaluate((l) => { localStorage.clear(); localStorage.setItem("erp.language", l); }, lang);
  await page.goto("/");
  await expect(page.locator('input[name="email"]')).toBeFocused();
  await page.keyboard.type(email); await page.keyboard.press("Tab"); await page.keyboard.type(PW); await page.keyboard.press("Enter");
  await page.waitForTimeout(1500);
}
async function box(page: Page, sel: string) { const l = page.locator(sel).first(); if (!(await l.count())) return null; return await l.boundingBox(); }

for (const lang of ["en", "ar"] as const) {
  test(`import walk ${lang}`, async ({ page }) => {
    test.setTimeout(180_000);
    fs.writeFileSync(`${OUT}/walk-${lang}.out`, "");
    await page.setViewportSize({ width: 1366, height: 768 });
    await start(page, lang, lang === "ar" ? "admin.ar@alnoor.example" : "admin@alnoor.example");
    log(lang, `dir=${await page.evaluate(() => document.documentElement.dir)}`);
    await page.keyboard.press("g"); await page.keyboard.press("o");
    await page.waitForTimeout(1500);
    log(lang, `url after G O: ${page.url()}`);
    const tag = `crit${lang}${Date.now() % 1000000}`;
    await page.keyboard.press("Alt+KeyI");
    const dialog = page.getByRole("dialog");
    await expect(dialog).toBeVisible();
    log(lang, `focused after Alt+I: ${await page.evaluate(() => document.activeElement?.getAttribute("data-testid") ?? document.activeElement?.tagName)}`);
    const header = lang === "ar"
      ? "اسم العميل,البريد الإلكتروني,الهاتف,المدينة,الدولة,حد الائتمان,عملة حد الائتمان,سعر صرف حد الائتمان,شريحة العميل,مدير الحساب,تاريخ مراجعة الائتمان,شريك مفضل"
      : "Customer Name,Email,Phone,City,Country,Credit limit,Credit limit currency,Credit limit exchange rate,Customer segment,Account manager,Credit review date,Preferred partner";
    const rows = [
      `${tag} Alpha Trading LLC,alpha@${tag}.example,+971 4 222 3333,Dubai,AE,25000,USD,3.6725,${lang === "ar" ? "جملة" : "Wholesale"},Sara,15/01/2027,${lang === "ar" ? "نعم" : "Yes"}`,
      `,bad-mail,,,,,,,,,,`,
      `${tag} Beta Steel FZE,beta@${tag}.example,+971 6 555 1212,Sharjah,AE,abc,AED,,Retail,Omar,31/02/2027,maybe`,
      `${tag} Gamma Metals,gamma@${tag}.example,,Abu Dhabi,AE,1000.50,AED,1,Distributor,Ali,01/03/2027,No`,
    ];
    const csv = "﻿" + [header, ...rows].join("\r\n") + "\r\n";
    fs.writeFileSync(`${OUT}/walk/import-${lang}.csv`, csv);
    await dialog.locator('[data-testid="import-file"]').setInputFiles({ name: `import-${lang}.csv`, mimeType: "text/csv", buffer: Buffer.from(csv) });
    await page.waitForTimeout(1500);
    const mapping = await dialog.locator('[data-testid="import-mapping"] tbody tr').allInnerTexts();
    log(lang, `mapping rows (${mapping.length}):\n  ` + mapping.map((m) => m.replace(/\s+/g, " ").slice(0, 160)).join("\n  "));
    log(lang, `native selects in dialog: ${await dialog.locator("select:visible").count()}  all selects: ${await dialog.locator("select").count()}`);
    await page.screenshot({ path: `${OUT}/0${lang === "en" ? 1 : 5}-${lang}-import-mapping.jpg`, type: "jpeg", quality: 60 });
    log(lang, `focused before check: ${await page.evaluate(() => document.activeElement?.getAttribute("data-testid") ?? document.activeElement?.textContent)}`);
    log(lang, `run disabled before mapping name: ${await dialog.locator('[data-testid="import-run"]').isDisabled()}  check disabled: ${await dialog.locator('[data-testid="import-check"]').isDisabled()}`);
    log(lang, `hint text: ${(await dialog.innerText()).replace(/\s+/g, " ").slice(-400)}`);
    const first = dialog.getByRole("combobox").first();
    await first.focus();
    await page.keyboard.press("Enter");
    await page.waitForTimeout(300);
    await page.keyboard.type(lang === "ar" ? "الاسم" : "Name");
    await page.waitForTimeout(300);
    await page.keyboard.press("Enter");
    await page.waitForTimeout(800);
    log(lang, `first combobox now: ${await first.innerText().catch(() => "?")} / value ${await first.inputValue().catch(() => "?")}`);
    for (let i = 0; i < 40; i++) { const t = await page.evaluate(() => document.activeElement?.getAttribute("data-testid")); if (t === "import-check") break; await page.keyboard.press("Tab"); }
    log(lang, `focused before Enter: ${await page.evaluate(() => document.activeElement?.getAttribute("data-testid"))}`);
    await page.keyboard.press("Enter");
    await page.waitForTimeout(2500);
    const body = await box(page, ".ie-body");
    const checked = await box(page, '[data-testid="import-checked"]');
    const issue = await box(page, '[data-testid="import-issues"] tbody tr');
    const err = await box(page, '[data-testid="import-errors"]');
    log(lang, `after check: body=${JSON.stringify(body)} checked=${JSON.stringify(checked)} firstIssue=${JSON.stringify(issue)} errorLink=${JSON.stringify(err)}`);
    log(lang, `report text: ${(await dialog.locator('[data-testid="import-report"]').innerText().catch(() => "none")).replace(/\s+/g, " ").slice(0, 1500)}`);
    log(lang, `announce: ${await dialog.locator('[data-testid="import-announce"]').innerText().catch(() => "none")}`);
    log(lang, `focused after check: ${await page.evaluate(() => document.activeElement?.getAttribute("data-testid") ?? document.activeElement?.tagName)}`);
    await page.screenshot({ path: `${OUT}/0${lang === "en" ? 2 : 6}-${lang}-import-check-report.jpg`, type: "jpeg", quality: 60 });
    // error file
    const href = await dialog.locator('[data-testid="import-errors"]').getAttribute("href", { timeout: 3000 }).catch(() => null);
    if (href) { const r = await page.request.get(href); const t = await r.text(); fs.writeFileSync(`${OUT}/walk/errors-${lang}.csv`, t); log(lang, `error file ${r.status()}:\n${t.slice(0, 1500)}`); }
    // keyboard: find skip option & run
    const skip = dialog.locator('input[type=radio][value="skip"], input[type=checkbox]').first();
    log(lang, `skip control count: ${await dialog.locator('input[value="skip"]').count()}`);
    // walk focus through dialog to list tab stops
    const stops: string[] = [];
    for (let i = 0; i < 25; i++) { await page.keyboard.press("Tab"); stops.push(await page.evaluate(() => { const a = document.activeElement as HTMLElement; return `${a?.tagName}:${a?.getAttribute("data-testid") ?? ""}:${(a?.getAttribute("aria-label") ?? a?.textContent ?? "").replace(/\s+/g, " ").slice(0, 50)}:${(a as HTMLInputElement).value ?? ""}`; })); }
    log(lang, `tab stops after check:\n  ${stops.join("\n  ")}`);
  });
}

async function focusTo(page: Page, pred: string, max = 40, key = "Tab") {
  for (let i = 0; i < max; i++) {
    const ok = await page.evaluate((p) => { const a = document.activeElement as HTMLInputElement; return p === "checkbox" ? a?.type === "checkbox" : a?.getAttribute("data-testid") === p; }, pred);
    if (ok) return true; await page.keyboard.press(key);
  }
  return false;
}
for (const lang of ["en", "ar"] as const) {
  test(`import commit walk ${lang}`, async ({ page }) => {
    test.setTimeout(180_000);
    const L = (s: string) => fs.appendFileSync(`${OUT}/walk2-${lang}.out`, s + "\n");
    fs.writeFileSync(`${OUT}/walk2-${lang}.out`, "");
    await page.setViewportSize({ width: 1366, height: 768 });
    await start(page, lang, lang === "ar" ? "admin.ar@alnoor.example" : "admin@alnoor.example");
    await page.keyboard.press("g"); await page.keyboard.press("o"); await page.waitForTimeout(1200);
    const csv = fs.readFileSync(`${OUT}/walk/import-${lang}.csv`, "utf8");
    const tag = csv.split("\r\n")[1].split(" ")[0];
    L(`tag ${tag}`);
    await page.keyboard.press("Alt+KeyI");
    const dialog = page.getByRole("dialog");
    await dialog.locator('[data-testid="import-file"]').setInputFiles({ name: `import-${lang}.csv`, mimeType: "text/csv", buffer: Buffer.from(csv) });
    await page.waitForTimeout(1500);
    // mapping memory: the first column should now be mapped as before
    L(`memory: first combobox value = ${await dialog.getByRole("combobox").first().inputValue().catch(() => "?")}; text: ${(await dialog.innerText()).match(/(as before|كما في المرة السابقة|remembered|[^.]*سابق[^.]*)/)?.[0] ?? "-"}`);
    L(`focused: ${await page.evaluate(() => document.activeElement?.getAttribute("data-testid") ?? document.activeElement?.textContent)}`);
    L(`checkbox reached: ${await focusTo(page, "checkbox", 40, "Shift+Tab")}`);
    await page.keyboard.press("Space");
    L(`run reached: ${await focusTo(page, "import-run")}`);
    await page.keyboard.press("Enter");
    await page.waitForTimeout(4000);
    L(`result: ${(await dialog.innerText().catch(() => "")).replace(/\s+/g, " ").slice(0, 700)}`);
    await page.screenshot({ path: `${OUT}/0${lang === "en" ? 3 : 7}-${lang}-import-done.jpg`, type: "jpeg", quality: 60 });
    await page.keyboard.press("Escape");
    await page.waitForTimeout(800);
    if (lang === "en") {
      await page.keyboard.press("Alt+KeyI");
      await dialog.locator('[data-testid="import-file"]').setInputFiles(`${OUT}/walk/import.xlsx`);
      await page.waitForTimeout(1500);
      L(`xlsx mapping: ${(await dialog.locator('[data-testid="import-mapping"] tbody tr').allInnerTexts()).map((t) => t.split("▾")[0].replace(/\s+/g, " ")).join(" | ")}`);
      L(`xlsx run reached: ${await focusTo(page, "import-run")}`);
      await page.keyboard.press("Enter");
      await page.waitForTimeout(3000);
      L(`xlsx result: ${(await dialog.innerText().catch(() => "")).replace(/\s+/g, " ").slice(0, 400)}`);
      await page.keyboard.press("Escape");
    }
  });
}

for (const lang of ["en", "ar"] as const) {
  test(`full export walk ${lang}`, async ({ page }) => {
    test.setTimeout(240_000);
    const L = (s: string) => fs.appendFileSync(`${OUT}/walk3-${lang}.out`, s + "\n");
    fs.writeFileSync(`${OUT}/walk3-${lang}.out`, "");
    await page.setViewportSize({ width: 1366, height: 768 });
    await start(page, lang, lang === "ar" ? "admin.ar@alnoor.example" : "admin@alnoor.example");
    // reach the screen by Ctrl+K
    await page.keyboard.press("Control+KeyK");
    await page.keyboard.type(lang === "ar" ? "التصدير الكامل" : "full export");
    await page.waitForTimeout(800);
    L(`palette: ${(await page.locator('[role="listbox"], [role="dialog"]').first().innerText().catch(() => "")).replace(/\s+/g, " ").slice(0, 300)}`);
    await page.keyboard.press("Enter");
    await page.waitForTimeout(1500);
    L(`url: ${page.url()}`);
    if (!page.url().includes("/importexport/exports")) { await page.goto("/importexport/exports"); await page.waitForTimeout(1500); L("went by URL"); }
    L(`page: ${(await page.locator("main").innerText()).replace(/\s+/g, " ").slice(0, 900)}`);
    L(`native selects: ${await page.locator("main select:visible").count()} command bar: ${await page.locator('main [role="toolbar"], main .command-bar').count()}`);
    await page.keyboard.press("Alt+KeyN");
    const seen = new Set<string>();
    let shot = false;
    for (let i = 0; i < 120; i++) {
      const pl = page.locator('[data-testid="export-progress"]').first();
      const t = (await pl.count()) ? await pl.innerText({ timeout: 2000 }).catch(() => "") : "";
      if (t) seen.add(t.replace(/\s+/g, " "));
      if (t && !shot && /\d+\s*%|٪/.test(t)) { await page.screenshot({ path: `${OUT}/${lang === "en" ? "04" : "08"}-${lang}-full-export-progress.jpg`, type: "jpeg", quality: 60 }); shot = true; }
      const rl = page.locator('[data-testid="exports-table"] tbody tr').first();
      const row = ((await rl.count()) ? await rl.innerText({ timeout: 2000 }).catch(() => "") : "").replace(/\s+/g, " ");
      if (/Ready|Succeeded|جاهز|اكتمل|تنزيل|Download/.test(row) && !t) break;
      await page.waitForTimeout(500);
    }
    L(`progress texts seen (${seen.size}):\n  ${[...seen].slice(0, 40).join("\n  ")}`);
    L(`first row: ${(await page.locator('[data-testid="exports-table"] tbody tr').first().innerText()).replace(/\s+/g, " ")}`);
    L(`rows: ${(await page.locator('[data-testid="exports-table"] tbody tr').allInnerTexts()).map((r) => r.replace(/\s+/g, " ")).join("\n  ")}`);
    await page.screenshot({ path: `${OUT}/${lang === "en" ? "09" : "10"}-${lang}-full-export-ready.jpg`, type: "jpeg", quality: 60 });
    const dl = page.waitForEvent("download", { timeout: 60_000 }).catch(() => null);
    await page.locator('[data-testid="export-download"]').first().focus();
    await page.keyboard.press("Enter");
    const d = await dl;
    L(`download: ${d ? d.suggestedFilename() : "none"}`);
    if (d) { const p = `${OUT}/walk/full-${lang}.zip`; await d.saveAs(p); L(`saved ${fs.statSync(p).size} bytes`); fs.unlinkSync(p); }
  });
}

test(`list export walk ar`, async ({ page }) => {
  test.setTimeout(120_000);
  page.setDefaultTimeout(8000);
  const L = (s: string) => fs.appendFileSync(`${OUT}/walk4-ar.out`, s + "\n");
  fs.writeFileSync(`${OUT}/walk4-ar.out`, "");
  await page.setViewportSize({ width: 1366, height: 768 });
  await start(page, "ar", "admin.ar@alnoor.example");
  await page.keyboard.press("g"); await page.keyboard.press("o"); await page.waitForTimeout(1200);
  await page.keyboard.type("Gulf Steel"); await page.waitForTimeout(2000);
  await page.keyboard.press("Alt+Shift+KeyR"); await page.waitForTimeout(1500);
  const menu = page.locator('[role="menu"], [role="dialog"]').first();
  L(`menu count ${await menu.count()}: ${(await menu.innerText().catch(() => "none")).replace(/\s+/g, " ").slice(0, 600)}`);
  L(`focused: ${await page.evaluate(() => (document.activeElement as HTMLElement)?.innerText?.slice(0, 80))}`);
  const d = page.waitForEvent("download", { timeout: 20_000 }).catch(() => null);
  const xl = page.locator('[role="menuitem"], [role="menu"] button').filter({ hasText: /Excel|XLSX|إكسل|اكسل/ }).first();
  L(`xlsx items: ${await xl.count()}`);
  if (await xl.count()) { await xl.focus(); await page.keyboard.press("Enter"); }
  const dd = await d; L(`download: ${dd?.suggestedFilename()}`);
  if (dd) { await dd.saveAs(`${OUT}/walk/list-ar.xlsx`); L(`size ${fs.statSync(`${OUT}/walk/list-ar.xlsx`).size}`); }
});
