import { open, signIn, shot } from "./lib.mjs";
const lang = process.argv[2] ?? "en";
const { browser, page, errors } = await open();
await signIn(page, lang === "ar" ? "admin.ar@alnoor.example" : "admin@alnoor.example");
await page.keyboard.press("g"); await page.keyboard.press("o");
await page.waitForSelector("[role=gridcell]"); await page.waitForTimeout(1500);
await page.locator("[role=gridcell]").nth(3).click();
await page.waitForTimeout(2500);
const tabs = await page.evaluate(() => [...document.querySelectorAll("[role=tab]")].map(t => t.innerText.trim()));
console.log("tabs", tabs);
const dateInputs = await page.evaluate(() => [...document.querySelectorAll("input")].filter(i => /dd\/mm|يوم|\//.test(i.placeholder)).map(i => ({ ph: i.placeholder, label: i.labels?.[0]?.innerText, v: i.value })));
console.log("date inputs visible", dateInputs);
const cf = page.getByRole("tab", { name: lang === "ar" ? /حقول|مخصص/ : /custom/i });
if (await cf.count()) { await cf.first().click(); await page.waitForTimeout(800); }
const di = await page.evaluate(() => [...document.querySelectorAll("input")].filter(i => /dd|\//.test(i.placeholder) || i.inputMode === "numeric").map(i => ({ ph: i.placeholder, label: i.labels?.[0]?.innerText, v: i.value, id: i.id })));
console.log("after custom tab", di);
const target = di.find(d => d.ph && /\//.test(d.ph));
if (target) {
  const inp = page.locator(`[id="${target.id}"]`);
  for (const s of ["15/06/2027", "2027-06-15", "1/6/2027", "15062027"]) {
    await inp.fill(""); await inp.focus(); await page.keyboard.type(s, { delay: 30 });
    console.log(JSON.stringify(s), "->", await inp.inputValue());
  }
  await inp.fill(""); await inp.focus(); await page.keyboard.type("15/06/2027", { delay: 30 });
  await page.keyboard.press("Control+s"); await page.waitForTimeout(2000);
  const msg = await page.evaluate(() => [...document.querySelectorAll("[role=alert],[role=status],.toast")].map(e => e.innerText.trim()).filter(Boolean));
  console.log("after save", await inp.inputValue(), msg);
  await shot(page, `03-date-typed-${lang}`);
}
console.log(errors);
await browser.close();
