import { browser, signIn, measureGrid, BASE } from './lib.mjs';
const SHOT = '/home/shan/evidence-staging/p18-visual-design/r8/';
const b = await browser();
const ctx = await b.newContext({ viewport: { width: 1440, height: 900 } }); const page = await ctx.newPage();
const errs = []; page.on('pageerror', e => errs.push(String(e))); page.on('response', r => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
await signIn(page, 'admin@alnoor.example');
await page.keyboard.press('Control+k'); await page.waitForTimeout(400);
await page.keyboard.type('Horizon Paper'); await page.waitForTimeout(1500);
const opts = await page.evaluate(() => [...document.querySelectorAll('[role=option]')].map(o => (o.getAttribute('aria-selected') === 'true' ? '*' : '') + o.textContent.trim().slice(0, 60)));
console.log('options', JSON.stringify(opts.slice(0, 10)));
// move to the first contact option
const idx = opts.findIndex(o => /C\d{6}/.test(o));
const sel = opts.findIndex(o => o.startsWith('*'));
for (let i = sel; i < idx; i++) await page.keyboard.press('ArrowDown');
await page.keyboard.press('Tab'); await page.waitForTimeout(800);
const after = await page.evaluate(() => [...document.querySelectorAll('[role=option], [role=menuitem]')].map(o => o.textContent.trim().slice(0, 60)));
console.log('after Tab', JSON.stringify(after.slice(0, 12)));
await page.screenshot({ path: SHOT + '06-palette-record-actions-en.jpg', type: 'jpeg', quality: 70 });
await page.keyboard.press('Escape'); await page.keyboard.press('Escape');
// themes
for (const th of ['Light', 'High contrast']) {
  const btn = page.getByRole('button', { name: th, exact: true });
  if (await btn.count()) await btn.first().click(); else console.log('no theme button', th);
  await page.waitForTimeout(500);
  console.log('theme', th, await page.evaluate(() => document.documentElement.dataset.theme));
}
await page.goto(BASE + '/numbering/sequences'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(2500);
await page.screenshot({ path: SHOT + '03-settings-numbering-en-hc-1440.jpg', type: 'jpeg', quality: 70 });
await page.getByRole('button', { name: 'Light', exact: true }).first().click(); await page.waitForTimeout(400);
await page.goto(BASE + '/contacts/contacts'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(1500);
await page.keyboard.press('Enter'); await page.waitForTimeout(2500);
console.log('url after Enter', page.url());
await page.screenshot({ path: SHOT + '07-contact-form-en-light.jpg', type: 'jpeg', quality: 70 });
// contrast of key text tokens in light and high contrast
console.log('errors', JSON.stringify(errs));
// reset theme to dark for later runs
await page.getByRole('button', { name: 'Dark', exact: true }).first().click().catch(() => {});
await page.waitForTimeout(800);
await b.close();
