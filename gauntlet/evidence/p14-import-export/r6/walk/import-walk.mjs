// Critic p14 r6: import by keyboard (Alt+I), mapping, Check only, error file, skip-and-import, custom fields; EN and AR.
import { chromium } from '/home/shan/critic/p14-import-export-r6/gauntlet/compare/node_modules/playwright-core/index.mjs';
import fs from 'node:fs';
const B = 'http://localhost:21450', OUT = '/home/shan/evidence-staging/p14-import-export/r6';
const lang = process.argv[2] || 'en';
const email = lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example';
const out = `${OUT}/walk/import-walk-${lang}.out`; fs.writeFileSync(out, '');
const log = (...a) => { const s = a.join(' '); console.log(s); fs.appendFileSync(out, s + '\n'); };
const browser = await chromium.launch({ executablePath: '/home/shan/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome' });
const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, acceptDownloads: true });
const page = await ctx.newPage();
const errors = [];
page.on('response', r => { if (r.status() >= 500) errors.push(`${r.status()} ${r.url()}`); });
page.on('pageerror', e => errors.push('pageerror ' + e.message));
await page.goto(B + '/');
await page.locator('input[name="email"]').focus();
await page.keyboard.type(email); await page.keyboard.press('Tab'); await page.keyboard.type('Demo-Pass-2026'); await page.keyboard.press('Enter');
await page.waitForTimeout(2500);
await page.keyboard.press('g'); await page.keyboard.press('o');
await page.waitForTimeout(2000);
log('url', page.url());
const tag = 'CRW' + Date.now().toString(36).toUpperCase();
const csv = `Name,Email,City,Customer segment,Credit review date,Preferred partner,Account manager\r\n` +
  `${tag} Alpha Trading,alpha@${tag.toLowerCase()}.example,Dubai,Wholesale,15/01/2027,Yes,Mariam\r\n` +
  `${tag} Beta Bad,not-an-email,Sharjah,Unknown segment,31/02/2027,maybe,\r\n` +
  `${tag} Gamma Steel,,Ajman,Retail,01/03/2027,No,Omar\r\n`;
fs.writeFileSync(`${OUT}/walk/import-${lang}.csv`, csv);
await page.keyboard.press('Alt+KeyI');
const dialog = page.getByRole('dialog');
await dialog.waitFor();
log('focused on open', await page.evaluate(() => document.activeElement?.getAttribute('data-testid')));
await dialog.locator('[data-testid="import-file"]').setInputFiles({ name: `import-${lang}.csv`, mimeType: 'text/csv', buffer: Buffer.from(csv) });
await page.waitForTimeout(2000);
const maps = await dialog.locator('[data-testid="import-mapping"] tbody tr').evaluateAll(rows => rows.map(r => r.querySelector('td')?.textContent + ' -> ' + (r.querySelector('select')?.selectedOptions[0]?.textContent ?? r.querySelector('[role=combobox]')?.textContent ?? '?')));
log('mapping', JSON.stringify(maps));
await page.screenshot({ path: `${OUT}/0${lang === 'ar' ? 6 : 5}-${lang}-import-mapping.jpg`, type: 'jpeg', quality: 55 });
// Check only (dry run) by keyboard: Tab until the Check button.
const press = async (re) => { for (let i = 0; i < 40; i++) { await page.keyboard.press('Tab'); const t = await page.evaluate(() => (document.activeElement?.textContent || document.activeElement?.getAttribute('aria-label') || '').trim()); if (re.test(t)) { log('focus', t); await page.keyboard.press('Enter'); return true; } } log('not reached', re); return false; };
await press(lang === 'ar' ? /^تحقق|فحص/ : /^Check/);
await page.waitForTimeout(3000);
log('after check', (await dialog.innerText()).replace(/\n+/g, ' | ').slice(0, 900));
const href = await dialog.locator('[data-testid="import-errors"]').getAttribute('href').catch(() => null);
if (href) { const r = await page.request.get(new URL(href, B).toString()); const body = await r.text(); fs.writeFileSync(`${OUT}/walk/import-errors-${lang}.csv`, body); log('error file', r.status(), body.replace(/\r?\n/g, ' || ').slice(0, 600)); }
await page.screenshot({ path: `${OUT}/walk/${lang}-import-checked.jpg`, type: 'jpeg', quality: 50 });
// Skip rows with problems: reach the checkbox by Tab and Space, then Import.
for (let i = 0; i < 40; i++) { await page.keyboard.press('Tab'); const isSkip = await page.evaluate(() => document.activeElement?.type === 'checkbox' || document.activeElement?.getAttribute('role') === 'checkbox' || document.activeElement?.type === 'radio'); const lbl = await page.evaluate(() => document.activeElement?.closest('label')?.textContent || document.activeElement?.getAttribute('aria-label') || ''); if (isSkip && /Skip|تجاهل الصفوف/.test(lbl)) { log('focus', lbl.trim()); await page.keyboard.press('Space'); break; } }
await press(lang === 'ar' ? /^استيراد/ : /^Import/);
await page.waitForTimeout(4000);
{ const t = (await dialog.innerText()).replace(/\n+/g, ' | '); log('after import', t.slice(t.length - 700)); }
await page.screenshot({ path: `${OUT}/0${lang === 'ar' ? 8 : 7}-${lang}-import-done.jpg`, type: 'jpeg', quality: 55 });
await page.keyboard.press('Escape');
log('tag', tag, 'server errors', JSON.stringify(errors));
await browser.close();
