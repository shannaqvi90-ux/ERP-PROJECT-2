import { chromium } from '/home/shan/critic/p07-audit-r10/gauntlet/compare/node_modules/playwright-core/index.mjs';
export const BASE = 'http://localhost:20750', OUT = '/home/shan/evidence-staging/p07-audit/r10/browser';
export async function open(lang, email) {
  const browser = await chromium.launch({ executablePath: '/home/shan/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome' });
  const page = await browser.newPage({ viewport: { width: 1600, height: 900 } });
  const errors = []; page.on('response', r => { if (r.status() >= 400) errors.push(`${r.status()} ${decodeURIComponent(r.url()).slice(0, 200)}`); }); page.on('pageerror', e => errors.push('pageerror ' + e.message));
  await page.goto(BASE + '/');
  await page.locator('input[name="email"]').fill(email || (lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example')); await page.locator('input[name="password"]').fill('Demo-Pass-2026'); await page.keyboard.press('Enter');
  await page.waitForSelector('nav'); await page.waitForTimeout(800);
  return { browser, page, errors };
}
export const txt = s => (s || '').replace(/\s+/g, ' ').trim();
