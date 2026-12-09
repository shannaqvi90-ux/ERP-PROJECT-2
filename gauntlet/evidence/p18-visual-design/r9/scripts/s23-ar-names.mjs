// Arabic: how the users list names a user vs how the palette (and its record actions) names the same user.
import { browser, signIn, BASE } from './lib.mjs';
const SHOT = '/home/shan/evidence-staging/p18-visual-design/r9/';
const b = await browser();
const ctx = await b.newContext({ viewport: { width: 1440, height: 900 }, colorScheme: 'light' });
const page = await ctx.newPage();
await signIn(page, 'admin.ar@alnoor.example');
await page.goto(BASE + '/identity/users?q=viewer%40alnoor.example'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(1500);
console.log('users list row (ar):', (await page.locator('tbody tr.list-row').first().innerText()).replace(/\s+/g, ' '));
await page.goto(BASE + '/identity/users?q=Majid%20Anil%20Pillai'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(1500);
console.log('users list row needle (ar):', (await page.locator('tbody tr.list-row').first().innerText()).replace(/\s+/g, ' '));
for (const q of ['viewer', 'Majid Anil Pillai', 'majid.pillai']) {
  await page.keyboard.press('Control+k'); await page.waitForTimeout(400);
  await page.keyboard.type(q); await page.waitForTimeout(1800);
  const groups = await page.evaluate(() => (document.querySelector('[role=dialog]')?.innerText ?? '').replace(/\n+/g, ' | ').slice(0, 400));
  console.log('palette', JSON.stringify(q), groups);
  await page.keyboard.press('Tab'); await page.waitForTimeout(800);
  const dir = await page.evaluate(() => getComputedStyle(document.querySelector('[role=dialog]')).direction);
  console.log('Tab', JSON.stringify(q), 'dir', dir, (await page.evaluate(() => [...document.querySelectorAll('[role=option]')].map(o => o.textContent.trim()))).join(' | '));
  if (q === 'viewer') await page.screenshot({ path: SHOT + '05-palette-user-actions-ar-light.jpg', type: 'jpeg', quality: 70 });
  await page.keyboard.press('Escape'); await page.waitForTimeout(200); await page.keyboard.press('Escape'); await page.waitForTimeout(300);
}
await b.close();
