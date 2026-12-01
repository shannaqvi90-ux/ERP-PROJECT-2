import { open, signIn, shot } from "./lib.mjs";
const { browser, page, errors } = await open({ colorScheme: "light" });
await signIn(page, "admin.ar@alnoor.example");
const act = () => page.evaluate(() => { const a = document.activeElement; return `${a?.tagName}[${a?.getAttribute("aria-label") ?? a?.getAttribute("name") ?? ""}] ${(a?.value ?? a?.innerText ?? "").slice(0, 30)}`; });
await page.keyboard.press("g"); await page.keyboard.press("o");
await page.waitForSelector("[role=gridcell]"); await page.waitForTimeout(1200);
await page.keyboard.press("/"); await page.keyboard.type("zzzqqq لا يوجد"); await page.waitForTimeout(2000);
const empty = await page.evaluate(() => document.querySelector("main")?.innerText.match(/[^\n]*(لا|ابدأ|أنشئ)[^\n]*/g)?.slice(0, 6));
console.log("empty state:", empty);
await shot(page, "10-ar-empty-state");
await page.keyboard.press("Escape"); await page.waitForTimeout(300);
await page.keyboard.press("Control+a").catch(() => {});
const sb = page.locator(".list-search input"); await sb.fill(""); await page.waitForTimeout(1500);
await page.locator("main table").focus();
await page.keyboard.press("ArrowDown"); await page.keyboard.press("Enter"); await page.waitForTimeout(2000);
console.log("after Enter focus:", await act());
// tab to first field and type
for (let i = 0; i < 12; i++) { await page.keyboard.press("Tab"); const a = await act(); if (a.startsWith("INPUT") || a.startsWith("TEXTAREA")) { console.log("field", a); break; } }
await page.keyboard.press("End"); await page.keyboard.type(" ت");
await page.keyboard.press("Control+s"); await page.waitForTimeout(2000);
const toast = await page.evaluate(() => [...document.querySelectorAll("[role=status],[role=alert]")].map(e => e.innerText.trim()).filter(Boolean));
console.log("toast", toast);
await shot(page, "11-ar-saved-toast");
// undo the change
await page.keyboard.press("Backspace"); await page.keyboard.press("Backspace"); await page.keyboard.press("Control+s"); await page.waitForTimeout(1500);
console.log("errors", errors);
await browser.close();
