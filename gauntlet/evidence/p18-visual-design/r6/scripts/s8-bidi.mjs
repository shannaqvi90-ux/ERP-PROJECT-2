import { open, signIn } from "./lib.mjs";
const { browser, page } = await open();
await signIn(page, "admin.ar@alnoor.example");
await page.keyboard.press("g"); await page.keyboard.press("o");
await page.waitForSelector("[role=gridcell]"); await page.waitForTimeout(1500);
const r = await page.evaluate(() => {
  const rows = [...document.querySelectorAll("main [role=row]")].slice(1, 4);
  return rows.map(row => [...row.querySelectorAll("[role=gridcell]")].slice(1, 5).map(c => {
    const el = c.querySelector("span[dir], bdi, span") ?? c;
    const tn = [...el.childNodes].find(n => n.nodeType === 3) ?? el.firstChild;
    const text = el.textContent;
    let first = null, last = null;
    if (tn && tn.nodeType === 3 && text.length > 3) {
      const rg = document.createRange(); rg.setStart(tn, 0); rg.setEnd(tn, 1); first = Math.round(rg.getBoundingClientRect().left);
      rg.setStart(tn, tn.length - 1); rg.setEnd(tn, tn.length); last = Math.round(rg.getBoundingClientRect().left);
    }
    const b = el.getBoundingClientRect();
    return { text: text.slice(0, 30), dir: getComputedStyle(el).direction, attrDir: el.getAttribute("dir"), boxL: Math.round(b.left), boxR: Math.round(b.right), firstCharX: first, lastCharX: last, cut: el.scrollWidth > el.clientWidth + 1 };
  }));
});
console.log(JSON.stringify(r, null, 1));
await browser.close();
