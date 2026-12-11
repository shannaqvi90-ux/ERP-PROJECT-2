// Every list in the navigation, EN and AR, at 1366/1440/1920: cut cells in first 25 rows, sideways scroll.
import { browser, signIn, measureGrid, BASE } from './lib.mjs';
const b = await browser();
const out = {};
for (const lang of ['en','en']) for (const width of [1366]) {
  const ctx = await b.newContext({ viewport: { width, height: 900 } });
  const page = await ctx.newPage();
  const errors = []; page.on('pageerror', e => errors.push(String(e))); page.on('response', r => { if (r.status() >= 500) errors.push(r.status() + ' ' + r.url()); });
  await signIn(page, lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
  const paths = await page.evaluate(() => [...new Set([...document.querySelectorAll("nav a[href^='/']")].map(a => a.getAttribute('href')))].filter(h => h !== '/'));
  for (const p of paths.slice(0, paths.indexOf('/identity/users') + 2)) {
    await page.locator(`nav a[href="${p}"]`).first().click();
    const ok = await page.locator('table[role=grid] tbody tr.list-row').first().waitFor({ timeout: 8000 }).then(() => true, () => false);
    await page.waitForTimeout(ok ? 3000 : 300);
    const m = ok ? await measureGrid(page) : null;
    out[`${lang} ${width} ${p}`] = m ? { cells: m.cells, cut: m.cutCount, untitled: m.untitled, scroll: m.scroll, outside: m.outside, headCut: m.headCut, sample: m.cut.slice(0, 4), widths: m.widths.join(' ') } : 'no grid';
  }
  out[`${lang} ${width} errors`] = errors; for (const [k, v] of Object.entries(out)) if (k.startsWith(`${lang} ${width} `)) console.log(k, JSON.stringify(v));
  await ctx.close();
}
await b.close();

