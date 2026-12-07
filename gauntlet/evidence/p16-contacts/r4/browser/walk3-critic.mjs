import { chromium } from 'playwright-core';
import { findChromium } from './lib/browser.mjs';
const BASE = 'http://localhost:21670', OUT = '/home/shan/evidence-staging/p16-contacts/r4/';
const log = (...a) => console.log(...a);
const browser = await chromium.launch({ executablePath: findChromium() });
const ctx = await browser.newContext({ viewport: { width: 1366, height: 900 } });
const page = await ctx.newPage(); const errors = [];
page.on('response', r => { if (r.status() >= 500) errors.push(`${r.status()} ${r.url()}`); });
page.on('pageerror', e => errors.push('pageerror ' + e.message));
await page.goto(BASE + '/'); await page.locator('input[name="email"]:focus').waitFor();
await page.keyboard.type('admin.ar@alnoor.example'); await page.keyboard.press('Tab'); await page.keyboard.type('Demo-Pass-2026'); await page.keyboard.press('Enter');
await page.locator('main h1').first().waitFor();
await page.keyboard.press('g'); await page.keyboard.press('o'); await page.locator('table[role=grid] tbody tr').first().waitFor();
// search by keyboard: '/' then type
await page.keyboard.press('/'); await page.keyboard.type('عبدالله العامري'); await page.keyboard.press('Enter'); await page.waitForTimeout(1500);
log('search rows', (await page.locator('table[role=grid] tbody tr').allInnerTexts()).slice(0, 3).map(s => s.replace(/\s+/g, ' ')));
await page.keyboard.press('Escape').catch(() => {});
// new contact in Arabic with credit limit in USD
await page.keyboard.press('Alt+n'); await page.locator('[data-field="nameAr"] input:focus').waitFor();
const ar = 'شركة الناقد للتجارة ' + (Date.now() % 100000);
await page.keyboard.type(ar);
await page.locator('[data-field="nameEn"] input').fill('Critic Arabic ' + (Date.now() % 100000));
const amt = page.locator('[data-field="creditLimitAmount"] input').first();
await amt.scrollIntoViewIfNeeded(); await amt.click(); await page.keyboard.type('10000'); await page.keyboard.press('Tab'); await page.keyboard.press('Control+a'); await page.keyboard.type('USD');
await page.keyboard.press('Control+s'); await page.waitForTimeout(2000);
log('after save', (await page.locator('aside').innerText()).split('\n').slice(0, 6).join(' / '));
log('money', (await page.locator('[data-field="creditLimitAmount"]').innerText()).replace(/\n/g, ' / '), await page.locator('[data-field="creditLimitAmount"] input').evaluateAll(es => es.map(e => e.value)));
await page.locator('[data-field="creditLimitAmount"]').scrollIntoViewIfNeeded();
await page.screenshot({ path: OUT + '07-credit-limit-usd-ar.jpg', type: 'jpeg', quality: 70 });
// archive by keyboard: focus the button and press Enter
const archive = page.locator('aside button', { hasText: 'أرشفة' }).first();
await archive.focus(); await page.keyboard.press('Enter'); await page.waitForTimeout(1200);
const dlg = page.locator('[role=dialog], [role=alertdialog]');
if (await dlg.count()) { log('archive dialog', (await dlg.first().innerText()).replace(/\n/g, ' / ')); await page.keyboard.press('Enter'); await page.waitForTimeout(1200); }
log('after archive', (await page.locator('aside').innerText()).split('\n').slice(0, 8).join(' / '));
await page.screenshot({ path: OUT + '08-contact-archived-ar.jpg', type: 'jpeg', quality: 70 });
const restore = page.locator('aside button', { hasText: 'استعادة' }).first();
log('restore button', await restore.count());
if (await restore.count()) { await restore.focus(); await page.keyboard.press('Enter'); await page.waitForTimeout(1200); }
log('after restore', (await page.locator('aside').innerText()).split('\n').slice(0, 8).join(' / '));
// section tabs in Arabic
log('section tabs', (await page.locator('aside [role=tab]').allInnerTexts()).join(' | '));
// duplicate warning in Arabic: new contact with an existing Arabic name
await page.keyboard.press('Escape'); await page.waitForTimeout(500);
await page.keyboard.press('Alt+n'); await page.locator('[data-field="nameAr"] input:focus').waitFor();
await page.keyboard.type(ar); await page.waitForTimeout(1500);
log('dup ar', (await page.locator('aside').innerText()).split('\n').slice(0, 12).join(' / '));
await page.screenshot({ path: OUT + '09-duplicate-warning-ar.jpg', type: 'jpeg', quality: 70 });
log('errors', errors);
await browser.close();
