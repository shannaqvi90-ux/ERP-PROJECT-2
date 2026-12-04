// Critic p11 r4: the user who may change companies only in ALN-DXB opens ALN-FZE (read-only for them) and adds a file by keyboard.
import { chromium } from 'playwright-core';
import { findChromium } from '/home/shan/critic/p11-attachments-r4/gauntlet/compare/lib/browser.mjs';
const BASE = 'http://localhost:21150', OUT = '/home/shan/evidence-staging/p11-attachments/r4/';
const browser = await chromium.launch({ executablePath: findChromium() });
const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
await page.goto(BASE + '/?domain=alnoor.example');
await page.locator('input[name=email]').fill('critic.xonly.mx91i23o'); await page.keyboard.press('Enter');
await page.locator('#signin-password').fill('Critic-Pass-2026!'); await page.keyboard.press('Enter');
await page.waitForLoadState('networkidle'); await page.waitForTimeout(800);
await page.goto(BASE + '/tenancy/companies/018dca08-f085-7831-a1c2-5d5b24cbb7d7'); await page.waitForLoadState('networkidle'); await page.waitForTimeout(1200);
const save = page.getByRole('button', { name: /^save$/i });
console.log('Save button visible:', await save.isVisible().catch(() => false), 'disabled:', await save.isDisabled().catch(() => null));
console.log('first input readonly:', await page.locator('main input[type=text]').first().evaluate(e => e.readOnly || e.disabled).catch(() => null));
await page.keyboard.press('Alt+KeyA'); await page.waitForTimeout(500);
const add = page.getByRole('button', { name: /add files/i }).first();
console.log('Add files offered on a company the user may not change:', await add.count());
if (await add.count()) {
  await add.focus();
  const [fc] = await Promise.all([page.waitForEvent('filechooser', { timeout: 5000 }).catch(() => null), page.keyboard.press('Enter')]);
  if (fc) { await fc.setFiles([{ name: 'forged-by-keyboard.txt', mimeType: 'text/plain', buffer: Buffer.from('not allowed here') }]); await page.waitForTimeout(2000); }
  console.log('uploaded shown:', (await page.locator('main').innerText()).includes('forged-by-keyboard.txt'));
}
await page.screenshot({ path: OUT + 'en-company-readonly-user-adds-file.jpg', type: 'jpeg', quality: 70 });
await browser.close();
