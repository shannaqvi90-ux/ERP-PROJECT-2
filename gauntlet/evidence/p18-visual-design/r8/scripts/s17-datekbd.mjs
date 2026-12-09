import { browser, signIn, BASE } from './lib.mjs';
const b = await browser();
for (const lang of ['ar','en']) {
const ctx = await b.newContext({ viewport: { width: 1440, height: 900 } }); const page = await ctx.newPage();
const errs=[]; page.on('pageerror', e => errs.push(String(e))); page.on('response', r => { if (r.status() >= 400 && r.url().includes('/api/')) errs.push(r.status() + ' ' + r.request().method()+' '+r.url()); });
await signIn(page, lang==='ar'?'admin.ar@alnoor.example':'admin@alnoor.example');
await page.goto(BASE + '/currency/rates'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(800);
await page.keyboard.press('Alt+n'); await page.waitForTimeout(1200);
const date = page.locator('.date-input input').first();
await date.focus(); const before = await date.inputValue();
await page.keyboard.press('Alt+ArrowDown'); await page.waitForTimeout(500);
const cal = await page.evaluate(() => { const g = document.querySelector('[role=grid], .calendar'); return g ? { dir: getComputedStyle(g).direction, focused: document.activeElement?.textContent?.trim(), label: document.activeElement?.getAttribute('aria-label') } : null; });
await page.keyboard.press(lang==='ar' ? 'ArrowLeft' : 'ArrowRight'); await page.waitForTimeout(200);
const after1 = await page.evaluate(() => document.activeElement?.getAttribute('aria-label') || document.activeElement?.textContent?.trim());
await page.keyboard.press('Enter'); await page.waitForTimeout(400);
console.log(lang, 'before', before, 'calendar', JSON.stringify(cal), 'after forward arrow', after1, 'value', await date.inputValue());
// fill the rest by keyboard and save: currency via SearchSelect
const fields = await page.evaluate(() => [...document.querySelectorAll('form input, form select, form [role=combobox]')].map(e => `${e.tagName}:${e.getAttribute('name')||e.getAttribute('aria-label')||''}`));
console.log(lang, 'fields', JSON.stringify(fields));
console.log(lang, 'errors', JSON.stringify(errs));
await ctx.close();
}
await b.close();
