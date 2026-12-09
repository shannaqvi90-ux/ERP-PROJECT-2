// Critic p03 r14 walk helpers (playwright-core from the compare harness, preinstalled Chromium).
import { createRequire } from 'node:module';
import fs from 'node:fs';
const require = createRequire('/home/shan/critic/p03-identity-r14-plant/gauntlet/compare/package.json');
const { chromium } = require('playwright-core');
export const BASE = process.env.BASE || 'http://localhost:20350';
export const OUT = '/home/shan/evidence-staging/p03-identity/r14';
export const PASS = 'Demo-Pass-2026';
const lines = [];
export function log(...a) { const s = a.map((x) => typeof x === 'string' ? x : JSON.stringify(x)).join(' '); lines.push(s); console.log(s); }
export function saveLog(name) { fs.writeFileSync(`${OUT}/walks/${name}`, lines.join('\n') + '\n'); }
export async function browser() { return chromium.launch({ executablePath: `${process.env.HOME}/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome`, headless: true }); }
export async function fresh(b, lang = 'en', viewport = { width: 1440, height: 900 }) {
  const ctx = await b.newContext({ viewport, locale: lang === 'ar' ? 'ar-AE' : 'en-US' });
  const page = await ctx.newPage();
  page.on('response', (r) => { if (r.status() >= 500) log(`!! ${r.status()} ${r.request().method()} ${r.url()}`); });
  page.on('pageerror', (e) => log(`!! pageerror ${e.message}`));
  await page.goto(BASE + '/');
  await page.evaluate((l) => { localStorage.clear(); localStorage.setItem('erp.language', l); }, lang);
  await page.goto(BASE + '/');
  await page.locator('input[name="email"]').waitFor();
  return { ctx, page };
}
export async function signIn(page, email, pw = PASS) {
  const f = page.locator('input[name="email"]');
  await f.waitFor();
  log(`email focused: ${await f.evaluate((e) => e === document.activeElement)}`);
  await page.keyboard.type(email); await page.keyboard.press('Tab'); await page.keyboard.type(pw); await page.keyboard.press('Enter');
}
export async function shot(page, name) { await page.screenshot({ path: `${OUT}/${name}`, type: 'jpeg', quality: 70 }); log(`screenshot ${name}`); }
export async function focused(page) { return page.evaluate(() => { const e = document.activeElement; return e ? `${e.tagName.toLowerCase()}${e.getAttribute('name') ? '[name=' + e.getAttribute('name') + ']' : ''}${e.getAttribute('aria-label') ? ' "' + e.getAttribute('aria-label') + '"' : ''} ${(e.textContent || '').trim().slice(0, 40)}` : 'none'; }); }
