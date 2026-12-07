// A user who holds tenancy.companies.update only in ALN-DXB opens ALN-FZE's company record (EN then AR).
import { chromium } from 'playwright-core';
const BASE = 'http://localhost:21170', OUT = '/home/shan/evidence-staging/p11-attachments/r5';
const exe = `${process.env.HOME}/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome`;
const browser = await chromium.launch({ executablePath: exe });
const page = await (await browser.newContext({ viewport: { width: 1440, height: 900 } })).newPage();
const errors = []; page.on('pageerror', e => errors.push(String(e)));
await page.goto(BASE + '/');
await page.locator('input[type=email], input[autocomplete=username]').first().fill(process.argv[2]);
await page.keyboard.press('Enter');
await page.locator('input[type=password]').first().fill('Critic-Pass-2026!');
await page.keyboard.press('Enter');
await page.waitForLoadState('networkidle');
const companies = await (await page.request.get(BASE + '/api/tenancy/companies')).json();
const fze = companies.items.find(c => c.code === 'ALN-FZE'); const dxb = companies.items.find(c => c.code === 'ALN-DXB');
for (const [label, c] of [['other-company', fze], ['own-company', dxb]]) {
  await page.goto(`${BASE}/tenancy/companies/${c.id}`); await page.waitForLoadState('networkidle');
  const s = page.locator('[data-testid="attachments"]'); await s.waitFor(); await page.waitForTimeout(800);
  await page.keyboard.press('Alt+a'); await page.waitForTimeout(400);
  console.log(label, 'add buttons', await s.getByRole('button', { name: /Add files|إضافة ملفات/ }).count(), 'delete buttons', await s.getByRole('button', { name: /^Delete|^حذف/ }).count(),
    'note:', (await s.locator('[data-testid="attachments-read-only"]').innerText().catch(() => '-')).slice(0, 140), 'files', await s.locator('tbody tr').count());
  if (label === 'other-company') await page.screenshot({ path: `${OUT}/${process.argv[3]||'en'}-other-company-files-read-only.jpg`, type: 'jpeg', quality: 60 });
}
// switch to Arabic from the top bar
await page.getByText('العربية', { exact: true }).first().click().catch(e => console.log('no lang button', String(e).slice(0, 80)));
await page.waitForTimeout(1500);
await page.goto(`${BASE}/tenancy/companies/${fze.id}`); await page.waitForLoadState('networkidle');
const s = page.locator('[data-testid="attachments"]'); await s.waitFor(); await page.waitForTimeout(800);
await page.keyboard.press('Alt+a'); await page.waitForTimeout(400);
console.log('ar dir', await page.evaluate(() => document.documentElement.dir), 'note:', await s.locator('[data-testid="attachments-read-only"]').innerText().catch(() => '-'), 'add', await s.getByRole('button', { name: /إضافة ملفات/ }).count());
await page.screenshot({ path: `${OUT}/ar-other-company-files-read-only.jpg`, type: 'jpeg', quality: 60 });
console.log('errors', errors.length);
await browser.close();
