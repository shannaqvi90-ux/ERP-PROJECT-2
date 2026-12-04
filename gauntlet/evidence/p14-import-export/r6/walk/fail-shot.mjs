import { chromium } from '/home/shan/critic/p14-import-export-r6/gauntlet/compare/node_modules/playwright-core/index.mjs';
const B = 'http://localhost:21450', OUT = '/home/shan/evidence-staging/p14-import-export/r6';
const browser = await chromium.launch({ executablePath: '/home/shan/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome' });
for (const [lang, email, n] of [['en', 'admin@alnoor.example', '09'], ['ar', 'admin.ar@alnoor.example', '10']]) {
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
  const page = await ctx.newPage();
  await page.goto(B + '/');
  await page.locator('input[name="email"]').focus();
  await page.keyboard.type(email); await page.keyboard.press('Tab'); await page.keyboard.type('Demo-Pass-2026'); await page.keyboard.press('Enter');
  await page.waitForTimeout(2500);
  await page.goto(B + '/importexport/exports'); await page.waitForTimeout(2500);
  console.log(lang, (await page.locator('main tbody tr').first().innerText()).replace(/\t/g, ' / '));
  await page.screenshot({ path: `${OUT}/${n}-${lang}-full-export-too-large.jpg`, type: 'jpeg', quality: 60 });
  await ctx.close();
}
await browser.close();
