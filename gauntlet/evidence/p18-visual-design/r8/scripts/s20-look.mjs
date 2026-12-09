import { browser, signIn, BASE } from './lib.mjs';
const b = await browser();
let ctx = await b.newContext({ viewport: { width: 1440, height: 900 } }); let page = await ctx.newPage();
await signIn(page, 'viewer@alnoor.example');
const btns = await page.evaluate(() => [...document.querySelectorAll('header button, footer button')].map(b => (b.getAttribute('aria-label') || b.textContent.trim()) + (b.getAttribute('aria-pressed') === 'true' ? '*' : '')));
console.log('buttons', JSON.stringify(btns));
await page.getByRole('button', { name: /high contrast/i }).first().click(); await page.waitForTimeout(500);
await page.getByRole('button', { name: /comfortable/i }).first().click(); await page.waitForTimeout(800);
console.log('set', await page.evaluate(() => ({ theme: document.documentElement.dataset.theme, density: document.documentElement.dataset.density })));
await ctx.close();
ctx = await b.newContext({ viewport: { width: 1440, height: 900 } }); page = await ctx.newPage();
await signIn(page, 'viewer@alnoor.example'); await page.waitForTimeout(800);
console.log('fresh device', await page.evaluate(() => ({ theme: document.documentElement.dataset.theme, density: document.documentElement.dataset.density })));
// group by status in contacts list
await page.goto(BASE + '/contacts/contacts'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(1000);
await page.getByRole('button', { name: /^Compact$/ }).first().click().catch(()=>{});
await page.getByRole('button', { name: /^High contrast$|^Dark$/ }).first().click().catch(()=>{});
await ctx.close(); await b.close();
