import { open, signIn, shot } from "./lib.mjs";
const { browser, page, errors } = await open({ colorScheme: "light" });
await signIn(page, "admin.ar@alnoor.example");
const act = () => page.evaluate(() => { const a = document.activeElement; return { tag: a?.tagName, label: a?.labels?.[0]?.innerText ?? a?.getAttribute("aria-label") ?? "", v: (a?.value ?? "").slice(0, 40) }; });
await page.keyboard.press("g"); await page.keyboard.press("o");
await page.waitForSelector("[role=gridcell]"); await page.waitForTimeout(1500);
console.log("focus after G O", await act());
await page.keyboard.press("ArrowDown"); await page.keyboard.press("Enter"); await page.waitForTimeout(2000);
console.log("after Enter", await act());
let found = null;
for (let i = 0; i < 40; i++) { await page.keyboard.press("Tab"); const a = await act(); console.log(i, a.tag, a.label.slice(0,30), a.v.slice(0,20)); if (a.tag === "INPUT" && /المدينة/.test(a.label)) { found = a; break; } }
console.log("city field", found);
if (found) {
  const old = found.v;
  await page.keyboard.press("Control+a"); await page.keyboard.type("العين");
  await page.keyboard.press("Control+s"); await page.waitForTimeout(1500);
  const toast = await page.evaluate(() => [...document.querySelectorAll("[role=status],[role=alert],.toast")].map(e => e.innerText.trim()).filter(Boolean));
  console.log("toast", toast);
  await shot(page, "11-ar-saved-toast");
  await page.keyboard.press("Control+a"); await page.keyboard.type(old); await page.keyboard.press("Control+s"); await page.waitForTimeout(1500);
  console.log("restored to", old, await act());
}
console.log("errors", errors);
await browser.close();
