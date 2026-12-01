import { open, signIn, BASE } from "./lib.mjs";
const w = +process.argv[2], lang = process.argv[3] ?? "en";
const { browser, page, errors } = await open({ width: w, height: 900 });
await signIn(page, lang === "ar" ? "admin.ar@alnoor.example" : "admin@alnoor.example");
const links = await page.evaluate(() => [...new Set([...document.querySelectorAll("nav a[href]")].map(a => a.getAttribute("href")).filter(h => h.startsWith("/")))]);
for (const href of links) {
  await page.goto(BASE + href); await page.waitForTimeout(2500);
  const r = await page.evaluate(() => {
    const out = {};
    for (const el of document.querySelectorAll("main *")) {
      if (!(el instanceof HTMLElement) || /visually-hidden|ie-sr|list-scroll/.test(el.className)) continue;
      const cs = getComputedStyle(el);
      if (cs.display === "none") continue;
      if (el.scrollWidth > el.clientWidth + 1 && (cs.overflowX !== "visible" || cs.textOverflow === "ellipsis") && el.innerText.trim() && ![...el.children].some(c => c.scrollWidth > c.clientWidth + 1)) {
        const td = el.closest("td,[role=gridcell]"); const tr = td?.parentElement; const tbl = el.closest("table,[role=grid]");
        const idx = td && tr ? [...tr.children].indexOf(td) : -1;
        const col = idx >= 0 ? (tbl.querySelectorAll("th,[role=columnheader]")[idx]?.innerText ?? "?").split("\n")[0] : "(" + el.tagName + "." + el.className.toString().slice(0, 18) + ")";
        out[col] = (out[col] ?? 0) + 1;
      }
    }
    const hs = document.querySelector(".list-scroll"); 
    return { cut: out, hscroll: hs ? hs.scrollWidth > hs.clientWidth + 1 : null };
  });
  if (Object.keys(r.cut).length || r.hscroll) console.log(w, lang, href, JSON.stringify(r));
}
console.log("errors", errors); await browser.close();
