import { open, text, focused, shot, BASE, OUT } from './lib.mjs';
const log = (...a) => console.log(...a);
const lang = process.argv[2] || 'en';
const { browser, page, writes } = await open(lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
const reqs = []; page.on('request', r => { if (r.url().includes('/api/reports/')) reqs.push(r.url().replace(BASE, '')); });
await page.goto(BASE + '/reports/catalog'); await page.waitForTimeout(2000);
await page.locator('main button').nth(3).focus(); // Roles and access (totals)
await page.keyboard.press('Enter'); await page.waitForTimeout(1000);
log('opened', await focused(page));
await page.keyboard.press('Enter'); await page.waitForTimeout(2500);
const doc = await text(page, 'main');
log(doc.slice(doc.length - 2500).replace(/\n+/g, ' / '));
await shot(page, `07-${lang}-report-totals`);
// users by role grouped by role
await page.locator('main button').nth(2).focus(); await page.keyboard.press('Enter'); await page.waitForTimeout(1000);
await page.selectOption('select[name=groupBy]', 'role'); 
await page.locator('[name=role]').focus(); await page.keyboard.press('Enter'); await page.waitForTimeout(6000);
const d2 = await text(page, 'main');
log('USERS BY ROLE', d2.slice(d2.indexOf('Group') > 0 ? 0 : 0).slice(-1800).replace(/\n+/g, ' / '));
log('dir of doc', await page.evaluate(() => [...document.querySelectorAll('[dir]')].map(e => e.tagName + ':' + e.getAttribute('dir')).slice(0, 8).join(' ')));
await shot(page, `08-${lang}-report-grouped`);
// PDF download via keyboard: Alt+R or Ctrl+P?
const dl = page.waitForEvent('download', { timeout: 60000 }).catch(e => null);
const pdfBtn = page.locator('main button', { hasText: /^PDF$/ });
await pdfBtn.first().focus(); await page.keyboard.press('Enter');
const d = await dl; if (d) { const p = OUT + `report-${lang}.pdf`; await d.saveAs(p); log('downloaded', d.suggestedFilename(), p); } else log('no download');
log('requests', reqs);
await browser.close();
