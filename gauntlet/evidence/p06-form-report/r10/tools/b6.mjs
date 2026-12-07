import { open, text, focused, shot, BASE } from './lib.mjs';
const log = (...a) => console.log(...a);
const lang = process.argv[2] || 'en';
const { browser, page, writes } = await open(lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
await page.goto(BASE + '/reports/catalog'); await page.waitForTimeout(2000);
// keyboard: Tab until the third report button
for (let i = 0; i < 12; i++) { await page.keyboard.press('Tab'); const f = await focused(page); if (/Users by role|المستخدمون حسب الدور/.test(f) || (await page.evaluate(() => document.activeElement?.innerText || '')).match(/Users by role|حسب الدور/)) break; }
log('focus', await focused(page)); await page.keyboard.press('Enter'); await page.waitForTimeout(1500);
log((await text(page, 'main')).slice(0, 1500).replace(/\n+/g, ' / '));
log(await page.evaluate(() => [...document.querySelectorAll('main input, main select, main button')].map(e => `${e.tagName}:${e.type||''}:${e.name||e.getAttribute('aria-label')||e.innerText.slice(0,30)}`).join(' | ')));
log('focus after open', await focused(page));
await shot(page, lang + '-report-params');
await browser.close();
