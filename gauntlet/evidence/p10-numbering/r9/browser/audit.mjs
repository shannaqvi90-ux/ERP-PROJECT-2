// Critic r9: the audit log rows of numbering in EN or AR, and the narrow-width list.
import { chromium } from 'playwright-core';
import fs from 'node:fs';

const lang = process.argv[2] ?? 'en';
const base = 'http://localhost:21050';
const out = '/home/shan/evidence-staging/p10-numbering/r9';
const user = lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example';
const log = [];
const errors = [];
const say = (s) => { log.push(s); console.log(s); };
const browser = await chromium.launch();
const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, timezoneId: 'Asia/Dubai' });
const page = await context.newPage();
page.on('pageerror', (e) => errors.push('pageerror ' + e.message));
page.on('response', (r) => { if (r.status() >= 500) errors.push(`${r.status()} ${r.url()}`); });
try {
  await page.goto(base + '/');
  await page.evaluate((l) => { localStorage.clear(); localStorage.setItem('erp.language', l); }, lang);
  await page.goto(base + '/');
  await page.locator('input[name="email"]').waitFor();
  await page.keyboard.type(user);
  await page.keyboard.press('Tab');
  await page.keyboard.type('Demo-Pass-2026');
  await page.keyboard.press('Enter');
  await page.locator('main h1').waitFor();
  await page.goto(base + '/audit/log');
  await page.locator('table[role=grid] tbody tr').first().waitFor();
  await page.keyboard.press('/');
  await page.keyboard.type(lang === 'ar' ? 'أمر بيع' : 'sales order');
  await page.waitForTimeout(2000);
  const rows = await page.locator('table[role=grid] tbody tr').allInnerTexts();
  say(`audit rows: ${rows.slice(0, 6).map((r) => r.replace(/\s+/g, ' ')).join('\n  ')}`);
  await page.screenshot({ path: `${out}/w-${lang}-05-audit-log.jpg`, type: 'jpeg', quality: 70 });
  // Narrow screen: the numbering list at 1024 px with a record open
  await page.setViewportSize({ width: 1024, height: 768 });
  await page.goto(base + '/numbering/sequences');
  await page.locator('table[role=grid] tbody tr').first().waitFor();
  await page.locator('table[role=grid] tbody tr').filter({ hasText: lang === 'ar' ? 'إشعار تسليم' : 'Delivery note' }).first().click();
  await page.locator('.list-record').waitFor();
  await page.waitForTimeout(800);
  const clipped = await page.evaluate(() => [...document.querySelectorAll('table[role=grid] tbody td')].filter((td) => td.scrollWidth > td.clientWidth + 1).map((td) => td.textContent.trim()).slice(0, 10));
  say(`clipped cells at 1024 with record open: ${JSON.stringify(clipped)}`);
  await page.screenshot({ path: `${out}/w-${lang}-06-narrow-delivery.jpg`, type: 'jpeg', quality: 70 });
} catch (e) {
  errors.push('script ' + e.message.split('\n')[0]);
}
say(`errors: ${errors.length ? errors.join(' ; ') : 'none'}`);
fs.writeFileSync(`${out}/browser/audit-${lang}.txt`, log.join('\n') + '\n');
await browser.close();
