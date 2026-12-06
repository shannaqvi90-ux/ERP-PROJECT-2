// Find a file again from anywhere: Ctrl+K, a part of its name, Enter (EN and AR).
import { chromium } from 'playwright-core';
const BASE = 'http://localhost:21170', OUT = '/home/shan/evidence-staging/p11-attachments/r5';
const exe = `${process.env.HOME}/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome`;
const browser = await chromium.launch({ executablePath: exe });
for (const lang of ['en', 'ar']) {
  const page = await (await browser.newContext({ viewport: { width: 1440, height: 900 } })).newPage();
  await page.goto(BASE + '/');
  await page.locator('input[type=email], input[autocomplete=username]').first().fill(lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
  await page.keyboard.press('Enter');
  await page.locator('input[type=password]').first().fill('Demo-Pass-2026');
  await page.keyboard.press('Enter');
  await page.waitForLoadState('networkidle'); await page.waitForTimeout(800);
  await page.keyboard.press('Control+k'); await page.waitForTimeout(400);
  await page.keyboard.type(lang === 'ar' ? 'TL-2026-7' : 'Trade licence TL'); await page.waitForTimeout(2500);
  const opts = await page.getByRole('option').allInnerTexts();
  console.log(lang, 'options', opts.length, opts.filter(o => /TL-2026|licence|رخصة/i.test(o)).slice(0, 4).map(o => o.replace(/\n/g, ' ')));
  if (lang === 'en') await page.screenshot({ path: `${OUT}/en-palette-file-search.jpg`, type: 'jpeg', quality: 60 });
  // move to the first file match and Enter
  const idx = opts.findIndex(o => /TL-2026/.test(o));
  if (idx >= 0) { await page.getByRole('option').nth(idx).hover(); for (let i = 0; i < idx; i++) await page.keyboard.press('ArrowDown'); }
  await page.keyboard.press('Enter'); await page.waitForTimeout(2500);
  console.log(lang, 'url', page.url(), 'dialog', (await page.getByRole('dialog').innerText().catch(() => '-')).split('\n')[0]);
}
await browser.close();
