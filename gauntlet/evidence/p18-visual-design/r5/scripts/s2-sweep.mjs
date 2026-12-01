import { open, signIn, shot, BASE } from "./lib.mjs";
const lang = process.argv[2] ?? "en";
const theme = process.argv[3] ?? "dark";
const email = lang === "ar" ? "admin.ar@alnoor.example" : "admin@alnoor.example";
const { browser, page, errors } = await open({ colorScheme: theme === "light" ? "light" : "dark" });
await signIn(page, email);
const links = await page.evaluate(() => [...new Set([...document.querySelectorAll("nav a[href]")].map(a => a.getAttribute("href")).filter(h => h.startsWith("/")))]);
const res = [];
for (const href of links) {
  await page.goto(BASE + href);
  await page.waitForTimeout(2500);
  for (const c of (await page.$$("main [role=gridcell], main td")).slice(0, 60)) { try { await c.hover({ timeout: 300 }); } catch {} }
  const r = await page.evaluate(() => {
    const out = [];
    const main = document.querySelector("main") ?? document.body;
    for (const el of main.querySelectorAll("*")) {
      if (!(el instanceof HTMLElement)) continue;
      if (el.classList.contains("visually-hidden") || el.classList.contains("list-scroll")) continue;
      const cs = getComputedStyle(el);
      if (cs.display === "none" || cs.visibility === "hidden") continue;
      const txt = (el instanceof HTMLInputElement ? el.value : (el.innerText ?? "")).trim();
      if (!txt) continue;
      const cut = el.scrollWidth > el.clientWidth + 1 && (cs.overflowX !== "visible" || cs.textOverflow === "ellipsis");
      if (!cut) continue;
      if ([...el.children].some(c => c.scrollWidth > c.clientWidth + 1)) continue;
      if (el.scrollHeight > el.clientHeight + 2 && cs.overflowY !== "visible" && el.scrollWidth <= el.clientWidth + 1) continue;
      let t = null, a = el;
      for (let i = 0; i < 4 && a; i++, a = a.parentElement) if (a.getAttribute && a.getAttribute("title")) { t = a.getAttribute("title"); break; }
      out.push({ tag: el.tagName, cls: (el.className?.toString() ?? "").slice(0, 30), txt: txt.slice(0, 40), titled: !!t });
    }
    return { cut: out.length, untitled: out.filter(x => !x.titled) };
  });
  res.push({ href, cut: r.cut, untitled: r.untitled.length, sample: r.untitled.slice(0, 4) });
}
console.log(JSON.stringify({ lang, theme, res, errors }, null, 1));
await browser.close();
