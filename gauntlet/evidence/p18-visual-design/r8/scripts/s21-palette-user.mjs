import { browser, signIn } from './lib.mjs';
const b = await browser();
const ctx = await b.newContext({ viewport: { width: 1440, height: 900 } }); const page = await ctx.newPage();
await signIn(page, 'admin@alnoor.example');
for (const q of ['viewer@alnoor', 'ALN-DXB', 'Administrator', 'USD']) {
  await page.keyboard.press('Control+k'); await page.waitForTimeout(400);
  await page.keyboard.type(q); await page.waitForTimeout(1600);
  const opts = await page.evaluate(() => [...document.querySelectorAll('[role=option]')].slice(0,3).map(o => (o.getAttribute('aria-selected') === 'true' ? '*' : '') + o.textContent.trim().slice(0, 60)));
  await page.keyboard.press('Tab'); await page.waitForTimeout(800);
  const after = await page.evaluate(() => [...document.querySelectorAll('[role=option], [role=menuitem]')].map(o => o.textContent.trim().slice(0, 60)));
  console.log(q, JSON.stringify(opts), '-> Tab', JSON.stringify(after.slice(0, 12)));
  await page.keyboard.press('Escape'); await page.keyboard.press('Escape'); await page.waitForTimeout(300);
}
await b.close();
