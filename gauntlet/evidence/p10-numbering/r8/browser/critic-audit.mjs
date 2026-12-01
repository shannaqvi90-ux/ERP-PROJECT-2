import { chromium } from "@playwright/test";
const OUT = "/home/shan/evidence-staging/p10-numbering/r8/browser";
const browser = await chromium.launch();
for (const [email, lang, q] of [["admin@alnoor.example","en","Purchase order"],["admin.ar@alnoor.example","ar","أمر شراء"]]) {
  const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  await page.goto("http://localhost:21050/");
  await page.evaluate((l) => { localStorage.clear(); localStorage.setItem("erp.language", l); }, lang);
  await page.goto("http://localhost:21050/");
  await page.waitForSelector('input[name="email"]:focus');
  await page.keyboard.type(email); await page.keyboard.press("Tab"); await page.keyboard.type("Demo-Pass-2026"); await page.keyboard.press("Enter");
  await page.waitForSelector("main h1");
  await page.goto("http://localhost:21050/audit/log");
  await page.waitForSelector("table[role=grid] tbody tr");
  const sb = page.locator("main h1 ~ * input, main input[type=search]").first(); await sb.focus(); console.log(lang, "focused before typing:", await page.evaluate(() => document.activeElement?.getAttribute("placeholder"))); await page.keyboard.type(q);
  await page.waitForTimeout(2500);
  const rows = (await page.locator("table[role=grid] tbody tr").allInnerTexts()).slice(0, 8).map(r => r.replace(/\s+/g, " "));
  console.log(lang, "rows:\n" + rows.join("\n"));
  await page.screenshot({ path: `${OUT}/w-${lang}-09-audit-log-numbering.jpg`, type: "jpeg", quality: 60 });
  // open the counter insert row (with Year) to see the full change
  const idx = rows.findIndex(r => /Year|السنة/.test(r));
  if (idx >= 0) {
    await page.locator("table[role=grid] tbody tr").nth(idx).click();
    await page.waitForTimeout(1500);
    const detail = await page.locator("main").innerText();
    const m = detail.replace(/\s+/g, " ");
    const at = m.search(/Year|السنة/);
    console.log(lang, "detail around year:", m.slice(Math.max(0, at - 300), at + 200));
    await page.screenshot({ path: `${OUT}/w-${lang}-10-audit-counter-row.jpg`, type: "jpeg", quality: 60 });
  }
  await page.close();
}
await browser.close();
