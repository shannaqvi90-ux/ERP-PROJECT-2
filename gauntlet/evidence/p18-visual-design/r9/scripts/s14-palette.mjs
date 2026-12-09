// Ctrl K: find a record, Tab for its actions, in EN and AR, for several kinds and roles.
import { browser, signIn, BASE } from './lib.mjs';
const SHOT = '/home/shan/evidence-staging/p18-visual-design/r9/';
const b = await browser();
const who = { en: 'admin@alnoor.example', ar: 'admin.ar@alnoor.example', viewer: 'viewer@alnoor.example' };
const queries = ['Shamma Waleed', 'C073519', 'Majid Anil', 'viewer', 'Administrator', 'USD', 'Zenith General'];
const opts = () => [...document.querySelectorAll('[role=option]')].map(o => (o.getAttribute('aria-selected') === 'true' ? '*' : '') + o.textContent.replace(/\s+/g, ' ').trim().slice(0, 90));
for (const [k, email] of Object.entries(who)) {
  const ctx = await b.newContext({ viewport: { width: 1440, height: 900 }, colorScheme: 'dark' });
  const page = await ctx.newPage();
  const errs = []; page.on('pageerror', e => errs.push(String(e))); page.on('response', r => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  await signIn(page, email);
  for (const q of queries) {
    await page.keyboard.press('Control+k'); await page.waitForTimeout(400);
    await page.keyboard.type(q); await page.waitForTimeout(1800);
    const found = await page.evaluate(opts);
    await page.keyboard.press('Tab'); await page.waitForTimeout(900);
    const after = await page.evaluate(opts);
    const head = await page.evaluate(() => (document.querySelector('[role=dialog]')?.innerText ?? '').split('\n').slice(0, 3).join(' | '));
    console.log(k, JSON.stringify(q), 'found', JSON.stringify(found.slice(0, 4)));
    console.log(k, JSON.stringify(q), 'Tab ->', JSON.stringify(after), 'head:', head.slice(0, 120));
    if (q === 'Shamma Waleed' && k !== 'viewer') await page.screenshot({ path: SHOT + `02-palette-contact-actions-${k}.jpg`, type: 'jpeg', quality: 70 });
    await page.keyboard.press('Escape'); await page.waitForTimeout(200); await page.keyboard.press('Escape'); await page.waitForTimeout(300);
  }
  console.log(k, 'errors', JSON.stringify(errs));
  await ctx.close();
}
await b.close();
