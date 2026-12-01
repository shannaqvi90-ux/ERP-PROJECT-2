import { open, signIn, BASE, OUT } from "./lib.mjs";
const { browser, page } = await open({ colorScheme: "light" });
await signIn(page, "admin.ar@alnoor.example");
await page.goto(BASE + "/numbering/sequences"); await page.waitForTimeout(2500);
for (const e of await page.$$("header *")) { try { await e.hover({ timeout: 200 }); } catch {} }
const r = await page.evaluate(() => {
  const hdr = [...document.querySelectorAll("header *")].filter(e => e instanceof HTMLElement && (e.innerText || e.placeholder || "").trim() && (e.scrollWidth > e.clientWidth + 1)).map(e => { let t = null; for (let a = e, i = 0; a && i < 4; a = a.parentElement, i++) if (a.title) { t = a.title; break; } return { tag: e.tagName, txt: (e.innerText || e.placeholder).slice(0, 40), title: t }; });
  const row = document.querySelectorAll("main [role=row]")[1];
  const cells = [...row.querySelectorAll("[role=gridcell]")].map(c => ({ text: c.textContent, dir: getComputedStyle(c.querySelector("span") ?? c).direction }));
  return { hdr, cells };
});
console.log(JSON.stringify(r, null, 1));
await page.screenshot({ path: `${OUT}/scratch-seq-row.png`, clip: { x: 500, y: 215, width: 440, height: 60 } });
await browser.close();
