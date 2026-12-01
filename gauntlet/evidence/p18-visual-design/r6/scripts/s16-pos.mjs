import { open, signIn, BASE } from "./lib.mjs";
const { browser, page } = await open({ colorScheme: "light" });
await signIn(page, "admin.ar@alnoor.example");
await page.goto(BASE + "/numbering/sequences"); await page.waitForTimeout(2500);
const r = await page.evaluate(() => {
  const row = document.querySelectorAll("main [role=row]")[1];
  const c = [...row.querySelectorAll("[role=gridcell]")][4];
  const walker = document.createTreeWalker(c, NodeFilter.SHOW_TEXT); const tn = walker.nextNode();
  const pos = []; for (let i = 0; i < tn.length; i++) { const rg = document.createRange(); rg.setStart(tn, i); rg.setEnd(tn, i + 1); pos.push(tn.data[i] + "@" + Math.round(rg.getBoundingClientRect().left)); }
  return pos.join(" ");
});
console.log(r);
await browser.close();
