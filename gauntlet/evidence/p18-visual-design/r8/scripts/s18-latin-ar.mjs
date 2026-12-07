import { browser, signIn, BASE } from './lib.mjs';
const b = await browser();
const scan = () => {
  const out = new Set();
  const w = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  for (let n = w.nextNode(); n; n = w.nextNode()) {
    const t = n.textContent.trim(); if (!t || !/[A-Za-z]{3,}/.test(t) || /[؀-ۿ]/.test(t)) continue;
    const el = n.parentElement; if (!el) continue; const r = el.getBoundingClientRect(); if (!r.width || !r.height) continue;
    if (el.closest('td, kbd, code, bdi, [translate=no], [lang=en], .visually-hidden, [aria-hidden=true], input, textarea, option')) continue;
    if (/^[A-Z0-9 ·\-+()&.,_/:@]+$/.test(t) || /@|https?:|\.(png|pdf|txt|csv|jpg)$/i.test(t)) continue;
    out.add(`${el.tagName.toLowerCase()}.${(el.className?.baseVal ?? el.className ?? '').toString().split(' ')[0]}: ${t.slice(0, 60)}`);
  }
  for (const el of document.querySelectorAll('[placeholder],[aria-label],[title]')) for (const a of ['placeholder','aria-label','title']) { const v = el.getAttribute(a); if (v && /[A-Za-z]{3,}/.test(v) && !/[؀-ۿ]/.test(v) && !el.closest('[translate=no], [lang=en], td') && !/^[A-Z0-9 ·\-+()&.,_/:@]+$/.test(v) && !/@|https?:|\.(png|pdf|txt|csv|jpg)$/i.test(v)) out.add(`@${a} ${el.tagName.toLowerCase()}: ${v.slice(0,60)}`); }
  return [...out];
};
const ctx = await b.newContext({ viewport: { width: 1440, height: 900 } }); const page = await ctx.newPage();
await signIn(page, 'admin.ar@alnoor.example');
const paths = await page.evaluate(() => [...new Set([...document.querySelectorAll("nav a[href^='/']")].map(a => a.getAttribute('href')))]);
for (const p of paths) {
  await page.goto(BASE + p); await page.waitForTimeout(2000);
  let r = await page.evaluate(scan); if (r.length) console.log(p, 'screen', JSON.stringify(r));
  const row = page.locator('tbody tr.list-row').first();
  if (await row.count()) { await row.click(); await page.waitForTimeout(1800);
    for (const tab of [null, ...await page.locator('[role=tablist] [role=tab]').all()]) { if (tab) { await tab.click().catch(()=>{}); await page.waitForTimeout(500); } r = await page.evaluate(scan); if (r.length) console.log(p, 'record', tab ? await tab.innerText().catch(()=>'') : '', JSON.stringify(r)); } }
}
await b.close();
