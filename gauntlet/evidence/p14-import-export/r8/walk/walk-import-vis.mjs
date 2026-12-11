// Critic walk: import contacts by keyboard (EN or AR), check only, error file, skip-and-import, then remember mapping on a 2nd file.
import { chromium } from 'playwright-core';
import fs from 'node:fs';
const [,, lang, login, tag] = process.argv;
const B = 'http://localhost:21450';
const S = '/home/shan/evidence-staging/p14-import-export/r8';
const shot = async (page, name) => { await page.screenshot({ path: `${S}/${name}.jpg`, type: 'jpeg', quality: 60 }); console.log('shot', name); };
const log = (...a) => console.log(...a);
const ar = lang === 'ar';
const hdr = ar ? 'اسم العميل,البريد,الهاتف,الشريحة,مدير الحساب,تاريخ مراجعة الائتمان,شريك مفضل,حد الائتمان,عملة الحد,سعر الصرف,رقم التسجيل الضريبي'
               : 'Customer Name,Customer Email,Phone,Segment,Account manager,Credit review date,Preferred partner,Credit limit,Credit limit currency,Credit limit exchange rate,TRN';
const good = ar ? `شركة الناقد ${tag} للتجارة` : `Critic ${tag} Trading LLC`;
const csv = '﻿' + hdr + '\r\n' +
  `${good},critic.${tag}@example.ae,+971 4 555 0101,Wholesale,Sara Ali,15/01/2027,yes,25000.00,USD,3.6725,100234567890003\r\n` +
  `,not-an-email,+971 4 555 0102,Nonexistent,Omar,31/02/2026,maybe,abc,XXX,,12\r\n`;
const file = `${S}/import-${lang}-${tag}.csv`; fs.writeFileSync(file, csv);
const exe = fs.readdirSync(process.env.HOME + '/.cache/ms-playwright').filter(d => /^chromium-\d+$/.test(d))[0];
const browser = await chromium.launch({ executablePath: `${process.env.HOME}/.cache/ms-playwright/${exe}/chrome-linux64/chrome` });
const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, acceptDownloads: true, locale: ar ? 'ar-AE' : 'en-GB' });
const page = await ctx.newPage();
const bad = []; page.on('response', r => { if (r.status() >= 500) bad.push(`${r.status()} ${r.url()}`); });
page.on('pageerror', e => bad.push('pageerror ' + e.message));
await page.goto(B + '/');
await page.locator('input[name="email"]:focus').waitFor();
await page.keyboard.type(login); await page.keyboard.press('Enter');
await page.locator('input[type="password"]:focus').waitFor();
await page.keyboard.type('Demo-Pass-2026'); await page.keyboard.press('Enter');
await page.waitForTimeout(2500);
log('dir', await page.evaluate(() => document.documentElement.dir), 'lang', await page.evaluate(() => document.documentElement.lang));
await page.keyboard.press('g'); await page.keyboard.press('o');
await page.waitForURL(/contacts/); await page.waitForTimeout(2000);
await page.keyboard.press('Alt+i');
await page.locator('[data-testid="import-file"]').waitFor();
log('focused on open:', await page.evaluate(() => document.activeElement?.getAttribute('data-testid')));
await shot(page, `w-${lang}-import-open`);
await page.locator('[data-testid="import-file"]').setInputFiles(file);
await page.locator('[data-testid="import-mapping"]').waitFor();
await page.waitForTimeout(800);
const mapping = await page.$$eval('[data-testid="import-mapping"] tbody tr', rows => rows.map(r => `${r.querySelector('th').textContent} -> ${r.querySelector('select').selectedOptions[0]?.textContent}${r.querySelector('.ie-source') ? ' [' + r.querySelector('.ie-source').textContent + ']' : ''}`));
log('mapping', JSON.stringify(mapping));
// Map any unmapped column by keyboard: focus its select and type the field label
const want = ar ? { 'اسم العميل': 'الاسم', 'البريد': 'البريد الإلكتروني', 'الشريحة': 'شريحة العميل', 'مدير الحساب': 'مدير الحساب', 'تاريخ مراجعة الائتمان': 'تاريخ مراجعة الائتمان', 'شريك مفضل': 'شريك مفضل', 'حد الائتمان': 'حد الائتمان', 'عملة الحد': 'عملة حد الائتمان', 'سعر الصرف': 'سعر صرف حد الائتمان', 'رقم التسجيل الضريبي': 'رقم التسجيل الضريبي' }
  : { 'Customer Name': 'Name', 'Customer Email': 'E-mail', 'Segment': 'Customer segment', 'TRN': 'Tax registration number (TRN)' };
const rows = page.locator('[data-testid="import-mapping"] tbody tr');
for (let i = 0; i < await rows.count(); i++) {
  const h = (await rows.nth(i).locator('th').textContent()).trim();
  const sel = rows.nth(i).locator('select');
  const cur = await sel.evaluate(s => s.selectedOptions[0]?.textContent ?? '');
  if (want[h] && !cur.startsWith(want[h])) {
    const value = await sel.evaluate((s, label) => [...s.options].find(o => o.textContent.trim().replace(/ \*$/, '') === label)?.value, want[h]);
    if (value === undefined) { log('no option for', h, want[h]); continue; }
    await sel.focus(); await sel.selectOption(value); await page.waitForTimeout(400);
    log('mapped', h, '->', want[h]);
  }
}
await page.waitForTimeout(800);
await shot(page, `w-${lang}-import-mapping`);
// Check only, by keyboard: Tab until the focused element is the Check button
const checkLabel = ar ? null : 'Check only';
let found = false;
for (let i = 0; i < 60 && !found; i++) {
  await page.keyboard.press('Tab');
  const t = await page.evaluate(() => document.activeElement?.textContent?.trim());
  if ((checkLabel && t === checkLabel) || (!checkLabel && await page.evaluate(() => { const a = document.activeElement; return a?.tagName === 'BUTTON' && a.nextElementSibling?.getAttribute('data-testid') === 'import-run'; }))) found = true;
}
log('check button reached by Tab:', found);
await page.keyboard.press('Enter');
await page.locator('[data-testid="import-checked"], [data-testid="import-failed"]').first().waitFor({ timeout: 30000 });
await page.waitForTimeout(500);
log('checked:', await page.locator('[data-testid="import-checked"]').textContent().catch(() => null));
log('issues:', JSON.stringify(await page.$$eval('[data-testid="import-issues"] tbody tr', rs => rs.map(r => r.innerText.replace(/\s+/g, ' ')))));
log("visibility", JSON.stringify(await page.evaluate(() => { const vis = el => { if (!el) return null; const r = el.getBoundingClientRect(); let p = el.parentElement; while (p && getComputedStyle(p).overflowY === "visible") p = p.parentElement; const pr = p ? p.getBoundingClientRect() : { top: 0, bottom: innerHeight }; return { top: Math.round(r.top), bottom: Math.round(r.bottom), clipTop: Math.round(pr.top), clipBottom: Math.round(pr.bottom), fullyVisible: r.top >= pr.top && r.bottom <= pr.bottom && r.bottom <= innerHeight, scroller: p?.className }; }; return { checked: vis(document.querySelector("[data-testid=import-checked]")), issues: vis(document.querySelector("[data-testid=import-issues]")), errors: vis(document.querySelector("[data-testid=import-errors]")) }; })));
await shot(page, `w-${lang}-import-check`);
// error file by keyboard
const link = page.locator('[data-testid="import-errors"]');
if (await link.count()) {
  await link.focus();
  const [dl] = await Promise.all([page.waitForEvent('download'), page.keyboard.press('Enter')]);
  const p = `${S}/w-${lang}-errors-${tag}.csv`; await dl.saveAs(p);
  log('error file:', fs.readFileSync(p, 'utf8').slice(0, 600));
}
// skip rows with problems: checkbox via keyboard (focus + Space)
await page.locator('.ie-skip input[type=checkbox]').focus(); await page.keyboard.press('Space');
await page.locator('[data-testid="import-run"]').focus(); await page.keyboard.press('Enter');
await page.locator('[data-testid="import-done"], [data-testid="import-failed"]').first().waitFor({ timeout: 60000 });
log('done:', await page.locator('[data-testid="import-done"]').textContent().catch(() => null), '| failed:', await page.locator('[data-testid="import-failed"]').textContent().catch(() => null));
log('focus after done:', await page.evaluate(() => document.activeElement?.textContent?.trim()));
await shot(page, `w-${lang}-import-done`);
await page.keyboard.press('Enter'); await page.waitForTimeout(800);
// Second file with the same headers: mapping remembered?
const file2 = `${S}/import2-${lang}-${tag}.csv`; fs.writeFileSync(file2, '﻿' + hdr + '\r\n' + `${good} B,critic.b.${tag}@example.ae,+971 4 555 0109,Retail,Ali,01/03/2027,no,100,AED,,100234567890011\r\n`);
await page.keyboard.press('Alt+i');
await page.locator('[data-testid="import-file"]').setInputFiles(file2);
await page.locator('[data-testid="import-mapping"]').waitFor(); await page.waitForTimeout(800);
log('mapping 2', JSON.stringify(await page.$$eval('[data-testid="import-mapping"] tbody tr', rows => rows.map(r => `${r.querySelector('th').textContent} -> ${r.querySelector('select').selectedOptions[0]?.textContent}${r.querySelector('.ie-source') ? ' [' + r.querySelector('.ie-source').textContent + ']' : ''}`))));
await page.keyboard.press('Escape'); await page.waitForTimeout(500);
log('5xx/pageerrors:', JSON.stringify(bad));
await browser.close();
