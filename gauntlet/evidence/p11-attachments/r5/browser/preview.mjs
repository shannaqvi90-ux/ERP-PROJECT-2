import { chromium } from 'playwright-core';
const BASE = 'http://localhost:21170';
const exe = `${process.env.HOME}/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome`;
const browser = await chromium.launch({ executablePath: exe });
const page = await (await browser.newContext({ viewport: { width: 1440, height: 900 } })).newPage();
await page.goto(BASE + '/');
await page.locator('input[type=email], input[autocomplete=username]').first().fill('admin@alnoor.example');
await page.keyboard.press('Enter');
await page.locator('input[type=password]').first().fill('Demo-Pass-2026');
await page.keyboard.press('Enter');
await page.waitForLoadState('networkidle');
await page.keyboard.press('g'); await page.keyboard.press('o');
await page.waitForURL(/contacts/); await page.waitForTimeout(800);
await page.keyboard.type('c-demo-1'); await page.waitForTimeout(1500); await page.keyboard.press('Enter');
const section = page.locator('[data-testid="attachments"]'); await section.waitFor(); await page.waitForTimeout(1000);
const id = /contacts\/([0-9a-f-]{36})/.exec(page.url())[1];
const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==', 'base64');
for (const [n, b] of [] && [['pv-a.txt', Buffer.from('first file text')], ['pv-b.png', png], ['pv-c.txt', Buffer.from('third file text')]]) {
  const r = await page.request.post(`${BASE}/api/attachments/contacts.contacts/${id}/files`, { headers: { 'X-File-Name': n, 'X-Erp-Request': '1', 'Content-Type': 'application/octet-stream' }, data: b });
  console.log('up', n, r.status());
}
await page.reload(); await section.waitFor(); await page.waitForTimeout(1500);
console.log('files', await section.locator('tbody tr').count());
await page.keyboard.press('Alt+a'); await page.waitForTimeout(300);
console.log('focus', await page.evaluate(() => document.activeElement?.textContent));
await page.keyboard.press('Enter'); await page.waitForTimeout(800);
const dlg = page.getByRole('dialog');
const title = async () => (await dlg.innerText().catch(() => '?')).split('\n')[0];
console.log('open', await title(), 'focus', await page.evaluate(() => document.activeElement?.textContent));
for (const k of ['ArrowRight', 'ArrowRight', 'ArrowLeft', 'ArrowLeft']) { await page.keyboard.press(k); await page.waitForTimeout(700); console.log(k, await title(), 'focus:', await page.evaluate(() => document.activeElement?.tagName + ' ' + (document.activeElement?.getAttribute('aria-label')||document.activeElement?.className))); }
await page.keyboard.press('Tab'); await page.waitForTimeout(200);
console.log('tab focus', await page.evaluate(() => document.activeElement?.textContent));
await dlg.getByRole('button', { name: 'Next' }).click({ timeout: 5000 }); await page.waitForTimeout(700); console.log('click Next', await title());
await page.screenshot({ path: '/home/shan/evidence-staging/p11-attachments/r5/en-preview-pdf-or-text.jpg', type: 'jpeg', quality: 60 });
await browser.close();

