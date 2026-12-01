import { open, signIn, shot, BASE } from "./lib.mjs";
const [lang, theme, name] = process.argv.slice(2);
const { browser, page, errors } = await open({ colorScheme: theme === "light" ? "light" : "dark" });
await signIn(page, lang === "ar" ? "admin.ar@alnoor.example" : "admin@alnoor.example");
// set theme through palette without saving? choose via palette command (it saves; we restore at end)
await page.evaluate((th) => { document.documentElement.dataset.theme = th; }, theme);
await page.keyboard.press("g"); await page.keyboard.press("o");
await page.waitForSelector("[role=gridcell]"); await page.waitForTimeout(1500);
await page.keyboard.press("ArrowDown"); await page.keyboard.press("ArrowDown"); await page.keyboard.press("Enter");
await page.waitForTimeout(2500);
const focus = await page.evaluate(() => { const a = document.activeElement; return a?.tagName + " " + (a?.getAttribute("aria-label") || a?.innerText?.slice(0, 40)); });
const cutForm = await page.evaluate(() => [...document.querySelectorAll("main input, main select, main label, main button, main dd, main dt, main h1, main h2")].filter(e => e.scrollWidth > e.clientWidth + 1 && !e.title && !e.closest("[title]")).map(e => e.tagName + ":" + (e.value || e.innerText).slice(0, 30)));
console.log(JSON.stringify({ lang, theme, focus, cutForm, errors }));
await shot(page, name);
await browser.close();
