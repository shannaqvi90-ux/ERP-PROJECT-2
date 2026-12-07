import { chromium } from '/home/shan/critic/p06-form-report-r10/gauntlet/compare/node_modules/playwright-core/index.mjs';
export const OUT='/home/shan/evidence-staging/p06-form-report/r10/browser/';
export const BASE='http://localhost:20650';
export async function open(email, { locale = 'en-GB' } = {}) {
  const browser = await chromium.launch({ executablePath: '/home/shan/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome' });
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale, timezoneId: 'Asia/Dubai', acceptDownloads: true });
  const page = await ctx.newPage();
  const writes = [];
  page.on('request', r => { if (['PUT', 'POST', 'PATCH', 'DELETE'].includes(r.method()) && r.url().includes('/api/')) writes.push(r.method() + ' ' + r.url().replace(BASE, '')); });
  page.on('response', r => { if (r.status() >= 500) console.log('5xx', r.status(), r.url()); });
  page.on('pageerror', e => console.log('PAGEERROR', e.message));
  await page.goto(BASE + '/');
  await page.locator('input[type=email]').waitFor();
  await page.keyboard.type(email); await page.keyboard.press('Tab');
  await page.keyboard.type('Demo-Pass-2026'); await page.keyboard.press('Enter');
  await page.waitForTimeout(2500);
  return { browser, ctx, page, writes };
}
export const text = (page, sel = 'body') => page.evaluate(s => document.querySelector(s)?.innerText ?? '', sel);
export const focused = page => page.evaluate(() => { const e = document.activeElement; return e ? `${e.tagName}[${e.getAttribute('name')||e.getAttribute('aria-label')||e.id||''}] "${(e.value??e.innerText??'').toString().slice(0,40)}"` : 'none'; });
export async function shot(page, name) { await page.screenshot({ path: OUT + name + '.jpg', type: 'jpeg', quality: 60 }); }
