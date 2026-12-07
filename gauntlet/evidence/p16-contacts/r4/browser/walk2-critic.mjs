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
await page.keyboard.type('admin@alnoor.example'); await page.keyboard.press('Tab'); await page.keyboard.type('Demo-Pass-2026'); await page.keyboard.press('Enter');
await page.locator('main h1').first().waitFor();
await page.keyboard.press('g'); await page.keyboard.press('o'); await page.locator('table[role=grid] tbody tr').first().waitFor();
// shortcuts help
await page.keyboard.press('?'); await page.waitForTimeout(700);
const help = await page.locator('[role=dialog]').allInnerTexts(); log('shortcuts', help.join(' ').replace(/\s+/g, ' ').slice(0, 1500));
await page.keyboard.press('Escape');
// new contact: duplicate name typed
await page.keyboard.press('Alt+n'); await page.locator('[data-field="nameEn"] input:focus').waitFor();
await page.keyboard.type('Abdullah Abdullah Al Ameri'); await page.waitForTimeout(1500);
log('dup warning', (await page.locator('aside').innerText()).split('\n').filter(l => /same|duplicate|already|may be/i.test(l)).join(' / '));
await page.screenshot({ path: OUT + '03b-duplicate-warning-en.jpg', type: 'jpeg', quality: 70 });
// credit limit in USD, no rate typed
await page.locator('[data-field="nameEn"] input').fill('Critic R4 USD limit ' + (Date.now() % 100000));
const fields = await page.locator('[data-field]').evaluateAll(es => es.map(e => e.getAttribute('data-field')));
log('fields', fields.join(','));
const amt = page.locator('[data-field="creditLimitAmount"] input, [data-field="creditLimit"] input').first();
await amt.scrollIntoViewIfNeeded(); await amt.click(); await page.keyboard.type('25000');
await page.keyboard.press('Tab'); await page.keyboard.press('Control+a'); await page.keyboard.type('USD'); await page.waitForTimeout(600);
log('money field before save', (await page.locator('[data-field="creditLimitAmount"]').innerText()).replace(/\n/g,' / '), await page.locator('[data-field="creditLimitAmount"] input').evaluateAll(es => es.map(e => e.getAttribute('aria-label') + '=' + e.value)));
await page.keyboard.press('Enter'); await page.waitForTimeout(2000);
const txt = await page.locator('aside').innerText();
log('after save', txt.split('\n').filter(l => /credit|rate|AED|USD|Saved|attention|limit/i.test(l)).join(' / ').slice(0, 800));
log('money field after save', (await page.locator('[data-field="creditLimitAmount"]').innerText()).replace(/\n/g,' / '), await page.locator('[data-field="creditLimitAmount"] input').evaluateAll(es => es.map(e => e.getAttribute('aria-label') + '=' + e.value)));
await page.locator('[data-field="creditLimitAmount"]').scrollIntoViewIfNeeded();
await page.screenshot({ path: OUT + '04-credit-limit-usd-en.jpg', type: 'jpeg', quality: 70 });
log('errors', errors);
await browser.close();
