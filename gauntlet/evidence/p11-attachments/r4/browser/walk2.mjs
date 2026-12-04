// Critic p11 r4: the company record's files by keyboard, in the language of the user who signs in.
import { chromium } from 'playwright-core';
import { findChromium } from '/home/shan/critic/p11-attachments-r4/gauntlet/compare/lib/browser.mjs';
const BASE = 'http://localhost:21150';
const OUT = '/home/shan/evidence-staging/p11-attachments/r4/';
const [email, prefix, route] = [process.argv[2] || 'admin@alnoor.example', process.argv[3] || 'en', process.argv[4] || '/tenancy/companies'];
const browser = await chromium.launch({ executablePath: findChromium() });
const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
const errors = []; page.on('pageerror', e => errors.push(e.message)); page.on('response', r => { if (r.status() >= 500) errors.push(`${r.status()} ${r.url()}`); });
await page.goto(BASE + '/?domain=alnoor.example');
await page.locator('input[name=email]').fill(email.split('@')[0]);
await page.keyboard.press('Enter');
await page.locator('#signin-password').fill('Demo-Pass-2026');
await page.keyboard.press('Enter');
await page.waitForLoadState('networkidle');
await page.waitForTimeout(1000);
await page.goto(BASE + route); await page.waitForLoadState('networkidle'); await page.waitForTimeout(800);
// open the first row by keyboard
const firstRow = page.locator('[role=row] a, table tbody tr a').first();
const href = await firstRow.getAttribute('href').catch(() => null);
console.log('first row link', href);
if (href) { await page.goto(BASE + href); } else { await page.locator('table tbody tr').first().click(); }
await page.waitForLoadState('networkidle'); await page.waitForTimeout(1000);
await page.screenshot({ path: OUT + `${prefix}-record-top.jpg`, type: 'jpeg', quality: 70 });
const paperclip = await page.getByRole('button', { name: /file|ملف|ملفات|مرفق/i }).allInnerTexts().catch(() => []);
console.log('buttons with files:', JSON.stringify(paperclip));
// Alt+A to the files
await page.keyboard.press('Alt+KeyA'); await page.waitForTimeout(600);
const focused = await page.evaluate(() => `${document.activeElement?.tagName} ${document.activeElement?.textContent?.trim().slice(0, 60)}`);
console.log('focus after Alt+A:', focused);
await page.screenshot({ path: OUT + `${prefix}-record-files.jpg`, type: 'jpeg', quality: 70 });
// add a file by keyboard: find Add files button, focus, Enter
const add = page.getByRole('button', { name: /add files|إضافة ملفات|أضف ملفات|إرفاق/i }).first();
console.log('add button count', await add.count(), await add.textContent().catch(() => ''));
let chooserOpened = false;
if (await add.count()) {
  await add.focus();
  const [fc] = await Promise.all([page.waitForEvent('filechooser', { timeout: 5000 }).catch(() => null), page.keyboard.press('Enter')]);
  let chooser = fc;
  if (!chooser) { const [fc2] = await Promise.all([page.waitForEvent('filechooser', { timeout: 5000 }).catch(() => null), page.keyboard.press('Space')]); chooser = fc2; console.log('Enter did not open chooser; Space:', !!fc2); }
  if (chooser) {
    chooserOpened = true;
    await chooser.setFiles([
      { name: `trade-licence-${prefix}.pdf`, mimeType: 'application/pdf', buffer: Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n') },
      { name: `tenancy-contract-${prefix}.txt`, mimeType: 'text/plain', buffer: Buffer.from('عقد إيجار — tenancy contract') },
    ]);
    await page.waitForTimeout(2500);
  }
}
await page.screenshot({ path: OUT + `${prefix}-record-after-upload.jpg`, type: 'jpeg', quality: 70 });
const listed = await page.locator('main').innerText();
console.log('listed pdf:', listed.includes(`trade-licence-${prefix}.pdf`), 'txt:', listed.includes(`tenancy-contract-${prefix}.txt`), 'chooser', chooserOpened);
console.log('dir', await page.evaluate(() => document.documentElement.dir), 'lang', await page.evaluate(() => document.documentElement.lang));
console.log('errors', JSON.stringify(errors));
await browser.close();
