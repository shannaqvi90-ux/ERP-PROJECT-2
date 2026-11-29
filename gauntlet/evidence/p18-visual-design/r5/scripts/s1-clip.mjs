import { open, signIn, shot } from "./lib.mjs";
const lang = process.argv[2] ?? "en";
const email = lang === "ar" ? "admin.ar@alnoor.example" : "admin@alnoor.example";
const { browser, page, errors } = await open();
await signIn(page, email);
await page.keyboard.press("g"); await page.keyboard.press("o");
await page.waitForSelector("[role=gridcell]", { timeout: 30000 });
await page.waitForTimeout(2000);
const scan = () => page.evaluate(() => {
  const out = [];
  const main = document.querySelector("main") ?? document.body;
  for (const el of main.querySelectorAll("*")) {
    if (!(el instanceof HTMLElement)) continue;
    const cs = getComputedStyle(el);
    if (cs.display === "none" || cs.visibility === "hidden") continue;
    const txt = (el.innerText ?? "").trim();
    if (!txt && !(el instanceof HTMLInputElement)) continue;
    const cut = el.scrollWidth > el.clientWidth + 1 && (cs.overflowX !== "visible" || cs.textOverflow === "ellipsis");
    if (!cut) continue;
    // titled if el or an ancestor within 3 levels has title
    let t = null, a = el;
    for (let i = 0; i < 4 && a; i++, a = a.parentElement) if (a.getAttribute && a.getAttribute("title")) { t = a.getAttribute("title"); break; }
    if (el.children.length && [...el.children].some(c => c.scrollWidth > c.clientWidth + 1)) continue; // report innermost
    out.push({ tag: el.tagName, cls: el.className?.toString().slice(0, 40), role: el.getAttribute("role"), txt: txt.slice(0, 40), title: t, sw: el.scrollWidth, cw: el.clientWidth });
  }
  return out;
});
let before = await scan();
// hover every cut element to trigger titles, then rescan
const cells = await page.$$("main [role=gridcell], main td");
for (const c of cells.slice(0, 200)) { try { await c.hover({ timeout: 500 }); } catch {} }
await page.waitForTimeout(500);
const after = await scan();
const handles = await page.evaluate(() => document.querySelectorAll(".list-resizer").length);
const headers = await page.evaluate(() => [...document.querySelectorAll("[role=columnheader]")].map(h => { const r = h.getBoundingClientRect(); return `${h.innerText.trim()}@${Math.round(r.left)}-${Math.round(r.right)}`; }));
console.log(JSON.stringify({ lang, cutBefore: before.length, untitledBefore: before.filter(x => !x.title).length, cutAfter: after.length, untitledAfter: after.filter(x => !x.title).length, sampleUntitled: after.filter(x => !x.title).slice(0, 15), handles, headers, errors }, null, 1));
await shot(page, `01-contacts-list-${lang}`);
// hover a name and check tooltip
await browser.close();
