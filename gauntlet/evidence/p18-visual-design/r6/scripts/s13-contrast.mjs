import { open, signIn, BASE, shot } from "./lib.mjs";
const { browser, page } = await open();
await signIn(page, "admin@alnoor.example");
const out = {};
for (const th of ["light", "dark", "hc"]) {
  for (const href of ["/contacts/contacts", "/tenancy/companies", "/"]) {
    await page.goto(BASE + href); await page.waitForTimeout(2000);
    await page.evaluate((t) => { document.documentElement.dataset.theme = t; }, th);
    await page.waitForTimeout(300);
    const r = await page.evaluate(() => {
      const parse = (c) => { const m = c.match(/[\d.]+/g); return m ? m.map(Number) : null; };
      const lum = ([r, g, b]) => { const f = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; }; return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b); };
      const bgOf = (el) => { for (let e = el; e; e = e.parentElement) { const c = parse(getComputedStyle(e).backgroundColor); if (c && (c.length < 4 || c[3] > 0.5)) return c; } return [255, 255, 255]; };
      const bad = []; let n = 0;
      for (const el of document.querySelectorAll("body *")) {
        if (!el.childNodes.length || ![...el.childNodes].some(x => x.nodeType === 3 && x.textContent.trim())) continue;
        const cs = getComputedStyle(el); if (cs.visibility === "hidden" || cs.display === "none" || el.closest(".visually-hidden,[aria-hidden=true]")) continue;
        const r = el.getBoundingClientRect(); if (!r.width || r.bottom < 0 || r.top > innerHeight) continue;
        if (el.closest("input:disabled,button:disabled,[aria-disabled=true]")) continue;
        n++;
        const fg = parse(cs.color); const bg = bgOf(el);
        const a = fg.length > 3 ? fg[3] : 1; const mix = fg.slice(0, 3).map((v, i) => v * a + bg[i] * (1 - a));
        const L1 = lum(mix), L2 = lum(bg); const ratio = (Math.max(L1, L2) + 0.05) / (Math.min(L1, L2) + 0.05);
        const big = parseFloat(cs.fontSize) >= 24 || (parseFloat(cs.fontSize) >= 18.66 && +cs.fontWeight >= 700);
        if (ratio < (big ? 3 : 4.5)) bad.push(`${el.tagName}.${(el.className + "").slice(0, 20)} "${el.textContent.trim().slice(0, 20)}" ${ratio.toFixed(2)}`);
      }
      return { n, bad: bad.length, sample: bad.slice(0, 4) };
    });
    out[`${th} ${href}`] = r;
  }
}
console.log(JSON.stringify(out, null, 1));
await browser.close();
