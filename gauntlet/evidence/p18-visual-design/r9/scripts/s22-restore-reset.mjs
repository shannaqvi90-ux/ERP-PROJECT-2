// Restore the contact archived by s21 through the palette; then Reset password of viewer in EN (cancel); focus after Add a rate.
import { browser, signIn, BASE } from './lib.mjs';
const SHOT = '/home/shan/evidence-staging/p18-visual-design/r9/';
const b = await browser();
const ctx = await b.newContext({ viewport: { width: 1440, height: 900 } });
const page = await ctx.newPage();
const errs = []; page.on('pageerror', e => errs.push(String(e))); page.on('response', r => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.request().method() + ' ' + r.url().slice(0, 120)); });
page.on('close', () => console.log('PAGE CLOSED'));
page.on('framenavigated', f => { if (f === page.mainFrame()) console.log('nav', f.url().replace(BASE, '')); });
const reqs = []; page.on('request', r => { if (r.method() !== 'GET') reqs.push(r.method() + ' ' + r.url().replace(BASE, '')); });
await signIn(page, 'admin@alnoor.example');
async function pick(q, re) {
  await page.keyboard.press('Control+k'); await page.waitForTimeout(400);
  await page.keyboard.type(q); await page.waitForTimeout(1800);
  await page.keyboard.press('Tab'); await page.waitForTimeout(800);
  const items = await page.evaluate(() => [...document.querySelectorAll('[role=option]')].map(o => o.textContent.replace(/\s+/g, ' ').trim()));
  const idx = items.findIndex(t => re.test(t)); if (idx < 0) { console.log('NO', q, JSON.stringify(items)); return false; }
  for (let i = 0; i < idx; i++) await page.keyboard.press('ArrowDown');
  await page.keyboard.press('Enter'); await page.waitForTimeout(2500); return true;
}
const focus = () => page.evaluate(() => { const a = document.activeElement; return a ? `${a.tagName} label=${a.getAttribute('aria-label') ?? ''} id=${a.id} name=${a.getAttribute('name') ?? ''} text=${(a.textContent || '').trim().slice(0, 40)}` : null; });
reqs.length = 0;
await pick('C073519', /^Restore/);
console.log('restore writes', JSON.stringify(reqs), 'url', page.url().replace(BASE, ''));
await page.goto(BASE + '/'); await page.waitForTimeout(1500);
reqs.length = 0;
await pick('viewer', /^Reset the password/);
console.log('reset url', page.url().replace(BASE, ''), 'focus', await focus(), 'writes', JSON.stringify(reqs));
console.log('reset visible text', (await page.locator('main').innerText()).replace(/\s+/g, ' ').slice(0, 900));
await page.screenshot({ path: SHOT + 'tmp-reset-en.jpg', type: 'jpeg', quality: 60 });
await page.keyboard.press('Escape'); await page.waitForTimeout(800);
console.log('after Esc writes', JSON.stringify(reqs));
await page.goto(BASE + '/'); await page.waitForTimeout(1500);
await pick('USD', /^Add a rate/);
console.log('add rate focus', await focus());
await page.waitForTimeout(2000);
console.log('add rate focus +2s', await focus());
await page.goto(BASE + '/'); await page.waitForTimeout(1500);
await pick('Administrator', /^Copy the role/);
console.log('copy role url', page.url().replace(BASE, ''), 'focus', await focus());
console.log('copy role text', (await page.locator('main').innerText()).replace(/\s+/g, ' ').slice(0, 500));
console.log('errors', JSON.stringify(errs));
await b.close();
