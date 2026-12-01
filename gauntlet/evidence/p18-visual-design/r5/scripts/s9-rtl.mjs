import { open, signIn, BASE } from "./lib.mjs";
const { browser, page, errors } = await open();
await signIn(page, "admin.ar@alnoor.example");
const links = await page.evaluate(() => [...new Set([...document.querySelectorAll("nav a[href]")].map(a => a.getAttribute("href")))]);
for (const href of links) {
  await page.goto(BASE + href); await page.waitForTimeout(2500);
  const r = await page.evaluate(() => {
    const bad = [];
    for (const el of document.querySelectorAll("main [dir=ltr]")) {
      const t = (el.value ?? el.textContent ?? "").trim();
      if (!/[؀-ۿ]/.test(t)) continue;
      const col = el.closest("[role=gridcell]") ? "cell" : el.tagName;
      bad.push({ col, t: t.slice(0, 30), cut: el.scrollWidth > el.clientWidth + 1 });
    }
    return { n: bad.length, cut: bad.filter(b => b.cut).length, sample: bad.slice(0, 3) };
  });
  if (r.n) console.log(href, JSON.stringify(r));
}
console.log("errors", errors);
await browser.close();
