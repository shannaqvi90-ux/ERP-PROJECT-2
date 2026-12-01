import { open, signIn, shot, BASE } from "./lib.mjs";
const { browser, page, errors } = await open({ width: +(process.argv[2] ?? 1440) });
await signIn(page, "admin@alnoor.example");
for (const href of ["/numbering/sequences", "/importexport/exports", "/audit/log"]) {
  await page.goto(BASE + href); await page.waitForTimeout(3000);
  const r = await page.evaluate(() => {
    const out = {};
    for (const el of document.querySelectorAll("main *")) {
      if (!(el instanceof HTMLElement)) continue;
      const cs = getComputedStyle(el);
      if (el.scrollWidth > el.clientWidth + 1 && (cs.overflowX !== "visible" || cs.textOverflow === "ellipsis") && el.innerText.trim() && ![...el.children].some(c => c.scrollWidth > c.clientWidth + 1)) {
        const td = el.closest("td,[role=gridcell]"); const tbl = el.closest("table,[role=grid]");
        const col = td && tbl ? (tbl.querySelectorAll("th,[role=columnheader]")[td.cellIndex]?.innerText ?? "?") : el.className.toString().slice(0, 20);
        const k = col.split("\n")[0]; out[k] = out[k] ?? { n: 0, ex: [] }; out[k].n++; if (out[k].ex.length < 2) out[k].ex.push(el.innerText.slice(0, 40) + ` (${el.clientWidth}/${el.scrollWidth}) pos=${getComputedStyle(el).position} cls=${el.className}`);
      }
    }
    return out;
  });
  console.log(href, JSON.stringify(r, null, 1));
  if (href.includes("sequences")) await shot(page, "x-seq-en");
}
console.log(errors); await browser.close();
