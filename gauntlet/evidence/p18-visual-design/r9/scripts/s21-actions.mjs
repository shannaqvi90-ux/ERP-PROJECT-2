// Run palette record actions by keyboard: copy TRN, e-mail, archive (and cancel), delete user (cancel), add a rate.
import { browser, signIn, BASE } from './lib.mjs';
const SHOT = '/home/shan/evidence-staging/p18-visual-design/r9/';
const b = await browser();
const lang = process.argv[2] || 'en';
const ctx = await b.newContext({ viewport: { width: 1440, height: 900 }, permissions: ['clipboard-read', 'clipboard-write'] });
const page = await ctx.newPage();
const errs = []; page.on('pageerror', e => errs.push(String(e))); page.on('response', r => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.request().method() + ' ' + r.url().slice(0, 120)); });
const reqs = []; page.on('request', r => { if (r.method() !== 'GET') reqs.push(r.method() + ' ' + r.url().replace(BASE, '')); });
await signIn(page, lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
async function pick(q, actionMatch) {
  await page.keyboard.press('Control+k'); await page.waitForTimeout(400);
  await page.keyboard.type(q); await page.waitForTimeout(1800);
  await page.keyboard.press('Tab'); await page.waitForTimeout(800);
  const items = await page.evaluate(() => [...document.querySelectorAll('[role=option]')].map(o => o.textContent.replace(/\s+/g, ' ').trim()));
  const idx = items.findIndex(t => actionMatch.test(t));
  if (idx < 0) { console.log('NO ACTION', q, actionMatch, JSON.stringify(items)); return false; }
  // move by keyboard to the action
  const sel = await page.evaluate(() => [...document.querySelectorAll('[role=option]')].findIndex(o => o.getAttribute('aria-selected') === 'true'));
  for (let i = sel; i < idx; i++) await page.keyboard.press('ArrowDown');
  await page.keyboard.press('Enter'); await page.waitForTimeout(2500);
  return true;
}
const state = async () => ({ url: page.url().replace(BASE, ''), dialog: (await page.locator('[role=dialog], [role=alertdialog]').first().innerText().catch(() => '')).replace(/\s+/g, ' ').slice(0, 200), toast: (await page.locator('[role=status], .toast').allInnerTexts().catch(() => [])).join(' | ').slice(0, 200), focus: await page.evaluate(() => { const a = document.activeElement; return a ? a.tagName + ' ' + (a.getAttribute('aria-label') || a.textContent || '').trim().slice(0, 60) : null; }) });

// 1 copy TRN
await page.goto(BASE + '/'); await page.waitForTimeout(1500);
if (await pick('C092870', /TRN|الضريبي/)) {
  console.log('copyTrn', JSON.stringify(await state()), 'clipboard=', await page.evaluate(() => navigator.clipboard.readText()).catch(e => 'ERR ' + e));
}
const trn = await page.evaluate(async () => { const r = await fetch('/api/contacts/contacts?q=C092870&take=1', { headers: { 'X-Erp-Request': '1' } }); return r.ok ? (await r.json()) : r.status; });
console.log('api contact', JSON.stringify(trn).slice(0, 400));
// 2 e-mail
const before = page.url();
await pick('C073519', /e-mail to|مراسلة/);
console.log('email', 'url before', before.replace(BASE, ''), 'after', JSON.stringify(await state()));
// 3 archive, then cancel
await page.goto(BASE + '/'); await page.waitForTimeout(1500);
reqs.length = 0;
await pick('C073519', /^Archive|^أرشفة/);
console.log('archive', JSON.stringify(await state()), 'writes', JSON.stringify(reqs));
await page.screenshot({ path: SHOT + `03-palette-archive-confirm-${lang}.jpg`, type: 'jpeg', quality: 70 });
await page.keyboard.press('Escape'); await page.waitForTimeout(800);
console.log('archive after Escape', JSON.stringify(await state()), 'writes', JSON.stringify(reqs));
// 4 delete user (cancel)
await page.goto(BASE + '/'); await page.waitForTimeout(1500);
reqs.length = 0;
await pick('viewer', /^Delete|^حذف/);
console.log('delete user', JSON.stringify(await state()), 'writes', JSON.stringify(reqs));
await page.keyboard.press('Escape'); await page.waitForTimeout(800);
console.log('delete after Escape', JSON.stringify(await state()), 'writes', JSON.stringify(reqs));
// 5 add a rate for USD
await page.goto(BASE + '/'); await page.waitForTimeout(1500);
await pick('USD', /Add a rate|إضافة سعر/);
console.log('add rate', JSON.stringify(await state()));
const form = await page.evaluate(() => [...document.querySelectorAll('input, select, [role=combobox]')].filter(e => e.offsetParent).slice(0, 8).map(e => (e.getAttribute('aria-label') || e.name || e.id) + '=' + (e.value ?? e.textContent).slice(0, 30)));
console.log('add rate fields', JSON.stringify(form));
await page.screenshot({ path: SHOT + `04-palette-add-rate-${lang}.jpg`, type: 'jpeg', quality: 70 });
// 6 reset password (cancel)
await page.goto(BASE + '/'); await page.waitForTimeout(1500);
reqs.length = 0;
await pick('viewer', /^Reset|^إعادة تعيين/);
console.log('reset', JSON.stringify(await state()), 'writes', JSON.stringify(reqs));
await page.keyboard.press('Escape'); await page.waitForTimeout(600);
console.log('errors', JSON.stringify(errs));
await b.close();
