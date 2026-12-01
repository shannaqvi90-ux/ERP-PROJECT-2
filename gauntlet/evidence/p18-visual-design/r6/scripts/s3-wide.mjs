import { open, signIn, shot } from "./lib.mjs";
const w = +process.argv[2];
const { browser, page, errors } = await open({ width: w, height: 1000 });
await signIn(page, "admin@alnoor.example");
await page.keyboard.press("g"); await page.keyboard.press("o");
await page.waitForSelector("[role=gridcell]"); await page.waitForTimeout(2000);
const r = await page.evaluate(() => {
  const cells = [...document.querySelectorAll("main [role=gridcell]")];
  let cut = 0, tot = 0;
  for (const c of cells) { const els = [c, ...c.querySelectorAll("span")]; if (c.innerText.trim()) tot++; if (els.some(e => e.scrollWidth > e.clientWidth + 1)) cut++; }
  const cols = [...document.querySelectorAll("[role=columnheader]")].map(h => { const r = h.getBoundingClientRect(); return `${h.innerText.split("\n")[0]}:${Math.round(r.width)}`; });
  return { tot, cut, cols, vw: innerWidth };
});
console.log(JSON.stringify(r), errors);
if (w === 1920) await shot(page, "02-contacts-1920");
await browser.close();
