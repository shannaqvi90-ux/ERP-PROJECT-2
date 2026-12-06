import { chromium } from 'playwright-core';
const BASE = 'http://localhost:21170';
const exe = `${process.env.HOME}/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome`;
const lang = process.argv[2];
const browser = await chromium.launch({ executablePath: exe });
const page = await (await browser.newContext({ viewport: { width: 1440, height: 900 } })).newPage();
await page.goto(BASE + '/');
await page.locator('input[type=email], input[autocomplete=username]').first().fill(lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
await page.keyboard.press('Enter');
await page.locator('input[type=password]').first().fill('Demo-Pass-2026');
await page.keyboard.press('Enter');
await page.waitForLoadState('networkidle');
await page.keyboard.press('g'); await page.keyboard.press('o');
await page.waitForURL(/contacts/); await page.waitForTimeout(800);
await page.keyboard.type('c-demo-1'); await page.waitForTimeout(1500); await page.keyboard.press('Enter');
await page.locator('[data-testid="attachments"]').waitFor();
for (const wait of [0, 1000, 3000]) {
  await page.waitForTimeout(wait);
  await page.keyboard.press('Alt+a'); await page.waitForTimeout(400);
  console.log(lang, 'wait', wait, 'focus', await page.evaluate(() => (document.activeElement?.outerHTML || '').slice(0, 100)));
}
console.log('clip', await page.locator('.attachments-toggle').getAttribute('aria-keyshortcuts'), await page.locator('.attachments-toggle').getAttribute('title'));
await page.locator('.record-header h2, .record-header').first().click();
await page.keyboard.press('Alt+a'); await page.waitForTimeout(400);
console.log(lang, 'after clicking header', await page.evaluate(() => (document.activeElement?.outerHTML || '').slice(0, 100)));
await browser.close();
