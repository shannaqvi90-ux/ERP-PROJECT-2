// Critic p16 r4: keyboard walkthrough in English and Arabic.
import { chromium } from 'playwright-core';
import { findChromium } from './lib/browser.mjs';
const BASE = 'http://localhost:21670';
const OUT = '/home/shan/evidence-staging/p16-contacts/r4/';
const log = (...a) => console.log(...a);
const browser = await chromium.launch({ executablePath: findChromium() });
async function session(email) {
  const ctx = await browser.newContext({ viewport: { width: 1366, height: 768 } });
  const page = await ctx.newPage();
  const errors = [];
  page.on('response', r => { if (r.status() >= 500) errors.push(`${r.status()} ${r.url()}`); });
  page.on('pageerror', e => errors.push('pageerror ' + e.message));
  await page.goto(BASE + '/');
  await page.locator('input[name="email"]:focus').waitFor();
  await page.keyboard.type(email); await page.keyboard.press('Tab');
  await page.keyboard.type('Demo-Pass-2026'); await page.keyboard.press('Enter');
  await page.locator('main h1').first().waitFor();
  return { ctx, page, errors };
}
async function shot(page, name) { await page.screenshot({ path: OUT + name, type: 'jpeg', quality: 70 }); log('shot', name); }

for (const [email, lang] of [['admin.ar@alnoor.example', 'ar']]) {
  const { ctx, page, errors } = await session(email);
  log('==', lang, 'dir', await page.evaluate(() => document.documentElement.dir), 'lang', await page.evaluate(() => document.documentElement.lang));
  // G then O: contacts by keyboard (as the keyboard-navigation driver does)
  await page.keyboard.press('g'); await page.keyboard.press('o');
  await page.locator('table[role=grid] tbody tr').first().waitFor();
  log('url', page.url());
  const header = await page.locator('table[role=grid] thead').innerText(); log('columns', header.replace(/\s+/g, ' | '));
  const total = await page.locator('main').innerText(); log('main text head', total.slice(0, 300).replace(/\n/g, ' / '));
  await shot(page, `0${lang === 'en' ? 1 : 5}-contacts-list-${lang}.jpg`);
  // New contact by keyboard: Alt+N, type, Enter
  await page.keyboard.press('Alt+n');
  await page.waitForTimeout(1500);
  log('after Alt+N url', page.url(), 'focused', await page.evaluate(() => { const a = document.activeElement; return a ? (a.closest('[data-field]')?.getAttribute('data-field') || a.tagName + ' ' + (a.getAttribute('aria-label')||'')) : null; }));
  if (!(await page.locator('[data-field] input:focus').count())) { await shot(page, 'ar-altn-debug.jpg'); }
  const nm = `Critic R4 ${lang} ${Date.now() % 100000} Trading LLC`;
  await page.keyboard.type(nm);
  await page.waitForTimeout(400);
  const codeField = page.locator('[data-field="code"]');
  log('reference field', await codeField.count() ? (await codeField.innerText()).replace(/\n/g, ' / ') : 'none');
  await page.keyboard.press('Enter');
  await page.waitForFunction(() => /\/contacts\/contacts\/[0-9a-f-]{36}/.test(location.pathname), null, { timeout: 15000 });
  await page.waitForTimeout(800);
  const head = await page.locator('main').innerText();
  log('saved; header', head.slice(0, 400).replace(/\n/g, ' / '));
  await shot(page, `0${lang === 'en' ? 2 : 6}-contact-saved-${lang}.jpg`);
  // Archive via button text then restore
  const aside = page.locator('aside');
  log('aside buttons', (await page.locator('aside button, main header button').allInnerTexts()).join(' | '));
  log('errors', errors);
  await ctx.close();
}
await browser.close();
