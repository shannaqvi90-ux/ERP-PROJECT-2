import { open, signIn, shot } from "./lib.mjs";
const lang = process.argv[2] ?? "en";
const { browser, page, errors } = await open();
await signIn(page, lang === "ar" ? "admin.ar@alnoor.example" : "admin@alnoor.example");
const items = () => page.evaluate(() => [...document.querySelectorAll("[role=option]")].map(o => o.innerText.replace(/\s+/g, " ").trim()).slice(0, 12));
const home = await page.evaluate(() => document.querySelector("main")?.innerText.slice(0, 700));
console.log("HOME:", home);
await shot(page, `04-home-${lang}`);
for (const q of [">", "#", "abdullah al ameri"]) {
  await page.keyboard.press("Control+k"); await page.waitForTimeout(500);
  await page.keyboard.type(q, { delay: 40 }); await page.waitForTimeout(1500);
  console.log(JSON.stringify(q), await items());
  if (q.startsWith("abd")) {
    await page.keyboard.press("Tab"); await page.waitForTimeout(800);
    console.log("TAB actions", await items());
    await shot(page, `05-palette-record-actions-${lang}`);
  }
  await page.keyboard.press("Escape"); await page.keyboard.press("Escape"); await page.waitForTimeout(300);
}
console.log(errors);
await browser.close();
