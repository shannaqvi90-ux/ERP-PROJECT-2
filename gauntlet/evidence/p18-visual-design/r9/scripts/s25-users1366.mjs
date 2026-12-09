// Users list at 1366 px, EN and AR: sideways scroll?
import { browser, signIn, measureGrid, BASE } from './lib.mjs';
const SHOT = '/home/shan/evidence-staging/p18-visual-design/r9/';
const b = await browser();
for (const lang of ['en', 'ar']) for (const how of ['nav', 'goto']) {
  const ctx = await b.newContext({ viewport: { width: 1366, height: 768 } });
  const page = await ctx.newPage();
  await signIn(page, lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
  if (how === 'nav') await page.locator('nav a[href="/identity/users"]').first().click(); else await page.goto(BASE + '/identity/users');
  await page.locator('table[role=grid] tbody tr.list-row').first().waitFor();
  for (const wait of [1000, 3000, 6000]) {
    await page.waitForTimeout(wait);
    const frame = await page.evaluate(() => { const g = document.querySelector('table[role=grid]'); const f = g.parentElement; return { sw: f.scrollWidth, cw: f.clientWidth, table: Math.round(g.getBoundingClientRect().width), roles: [...document.querySelectorAll('tbody tr.list-row')].slice(0, 25).map(r => r.lastElementChild?.textContent?.trim()).filter(Boolean).sort((a, b) => b.length - a.length)[0] }; });
    const m = await measureGrid(page);
    console.log(lang, how, '+' + wait, JSON.stringify(frame), m.widths.join(' '));
  }
  if (how === 'nav') await page.screenshot({ path: SHOT + `07-users-${lang}-1366.jpg`, type: 'jpeg', quality: 70 });
  await ctx.close();
}
await b.close();
