// Critic r10 keyboard walk of document numbering, EN or AR. Usage: node walk.mjs en|ar
// Run from a folder that has playwright-core 1.63 installed (NODE_PATH or cwd).
import { chromium } from 'playwright-core';
import fs from 'node:fs';

const lang = process.argv[2] ?? 'en';
const base = 'http://localhost:21050';
const out = '/home/shan/evidence-staging/p10-numbering/r10';
const user = lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example';
const T = lang === 'ar'
  ? { contact: 'جهة اتصال', tax: 'فاتورة ضريبية', po: 'أمر شراء' }
  : { contact: 'contact', tax: 'tax invoice', po: 'purchase order' };
const log = [];
const errors = [];
const client4xx = [];
const say = (s) => { log.push(s); console.log(s); };

const browser = await chromium.launch();
const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: lang === 'ar' ? 'ar-AE' : 'en-GB', timezoneId: 'Asia/Dubai' });
const page = await context.newPage();
page.on('pageerror', (e) => errors.push('pageerror ' + e.message));
page.on('response', (r) => {
  if (r.status() >= 500) errors.push(`${r.status()} ${r.url()}`);
  else if (r.status() >= 400) client4xx.push(`${r.status()} ${r.request().method()} ${r.url().replace(base, '')}`);
});
const shot = async (name) => { await page.screenshot({ path: `${out}/${name}.jpg`, type: 'jpeg', quality: 70 }); say(`shot ${name}`); };
const focused = async () => page.evaluate(() => { const a = document.activeElement; return a ? `${a.tagName.toLowerCase()}[name=${a.getAttribute('name') ?? ''}] aria=${a.getAttribute('aria-label') ?? ''} value=${a.value ?? ''} text=${(a.textContent ?? '').trim().slice(0, 40)}` : 'none'; });
const panel = async () => (await page.locator('.list-record').innerText()).replace(/\n+/g, ' | ');

async function openBySearch(text) {
  await page.keyboard.press('Escape');
  await page.waitForTimeout(300);
  await page.keyboard.press('/');
  say(`after / focus: ${await focused()}`);
  await page.keyboard.press('Control+a');
  await page.keyboard.type(text);
  await page.waitForTimeout(1200);
  const rows = await page.locator('table[role=grid] tbody tr').allInnerTexts();
  say(`search "${text}" rows (${rows.length}): ${rows.slice(0, 4).map((r) => r.replace(/\s+/g, ' ')).join(' | ')}`);
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('Enter');
  await page.locator('.list-record').waitFor();
  await page.waitForTimeout(900);
  say(`opened; focus: ${await focused()}`);
}

try {
  await page.goto(base + '/');
  await page.evaluate((l) => { localStorage.clear(); localStorage.setItem('erp.language', l); }, lang);
  await page.goto(base + '/');
  await page.locator('input[name="email"]').waitFor();
  await page.keyboard.type(user);
  await page.keyboard.press('Tab');
  await page.keyboard.type('Demo-Pass-2026');
  await page.keyboard.press('Enter');
  await page.locator('main h1').waitFor();
  say(`signed in; dir=${await page.evaluate(() => document.documentElement.dir)} lang=${await page.evaluate(() => document.documentElement.lang)}`);

  await page.locator('main').focus();
  await page.keyboard.press('g');
  await page.keyboard.press('n');
  await page.waitForURL(/numbering\/sequences/);
  await page.locator('table[role=grid] tbody tr').first().waitFor();
  say(`G N -> ${page.url()} h1=${await page.locator('main h1').textContent()}`);
  await shot(`w-${lang}-01-list`);

  // 1. The workspace-wide Contact sequence: what it shows and whether it tells the truth.
  await openBySearch(T.contact);
  say(`contact panel: ${(await panel()).slice(0, 1400)}`);
  await shot(`w-${lang}-02-contact-sequence`);

  // 2. Tax invoice: a two-digit fixed year with no reset must be refused, with the reason in this language.
  await openBySearch(T.tax);
  const prefix = page.locator('.list-record input[name="prefix"]');
  await prefix.focus();
  await page.keyboard.press('Control+a');
  await page.keyboard.type('INV26-');
  await page.keyboard.press('Tab'); // digits
  await page.keyboard.press('Tab'); // suffix
  await page.keyboard.press('Tab'); // starts again
  say(`reset field focus: ${await focused()}`);
  // choose "Never" by keyboard: the last option
  await page.keyboard.press('End');
  await page.waitForTimeout(300);
  say(`reset field after End: ${await focused()}`);
  await page.keyboard.press('Control+s');
  await page.waitForTimeout(1500);
  const alerts = await page.locator('.list-record [role=alert], .list-record .field-error, .list-record [aria-invalid=true]').allInnerTexts().catch(() => []);
  say(`after Ctrl+S alerts: ${JSON.stringify(alerts)}`);
  say(`tax panel: ${(await panel()).slice(0, 1200)}`);
  await shot(`w-${lang}-03-tax-two-digit-year`);
  await page.keyboard.press('Escape');
  await page.waitForTimeout(400);
  // discard if a dialog asks
  const dlg = page.locator('[role=dialog], [role=alertdialog]');
  if (await dlg.count()) { say(`dialog: ${(await dlg.first().innerText()).replace(/\n+/g, ' | ')}`); await page.keyboard.press('Tab'); say(`dialog focus before Enter: ${await focused()}`); await page.keyboard.press('Enter'); await page.waitForTimeout(600); say(`after discard: focus ${await focused()}; panel open=${await page.locator('.list-record').count()}`); await page.keyboard.press('/'); say(`'/' after discard -> ${await focused()}`); if (!(await focused()).startsWith('input')) { say('FALLBACK: focusing the grid by script'); await page.locator('table[role=grid] tbody tr').first().focus().catch(() => {}); await page.locator('table[role=grid]').focus().catch(() => {}); say(`after fallback focus: ${await focused()}`); } }

  // 3. The main job: purchase order with yearly reset, preview, save, history.
  await openBySearch(T.po);
  await page.locator('.list-record input[name="prefix"]').focus();
  await page.keyboard.press('Control+a');
  await page.keyboard.type('PO-{YYYY}-');
  await page.keyboard.press('Tab');
  await page.keyboard.press('Control+a');
  await page.keyboard.type('6');
  await page.keyboard.press('Tab');
  await page.keyboard.press('Tab');
  say(`reset focus: ${await focused()}`);
  await page.keyboard.press('Home');
  await page.waitForTimeout(400);
  say(`reset after Home: ${await focused()}`);
  say(`preview: ${(await page.locator('.nb-preview').innerText()).replace(/\s+/g, ' ')}`);
  await page.locator('.list-record input[name="prefix"]').focus();
  await page.keyboard.press('Control+s');
  await page.waitForTimeout(1500);
  say(`after Ctrl+S: ${(await panel()).slice(0, 500)}`);
  await shot(`w-${lang}-04-po-saved`);
  await page.keyboard.press('Alt+y');
  await page.waitForTimeout(1200);
  say(`after Alt+Y focus: ${await focused()}`);
  const hist = await panel();
  const idx = hist.search(/History|السجل|التاريخ|سجل/);
  say(`history text: ${hist.slice(Math.max(0, idx), idx + 700)}`);
  await shot(`w-${lang}-05-history`);
} catch (e) {
  errors.push('script ' + e.message.split('\n')[0]);
  await shot(`w-${lang}-error`);
}
say(`client 4xx: ${client4xx.length ? client4xx.join(' ; ') : 'none'}`);
say(`errors: ${errors.length ? errors.join(' ; ') : 'none'}`);
fs.mkdirSync(`${out}/browser`, { recursive: true });
fs.writeFileSync(`${out}/browser/walk-${lang}.txt`, log.join('\n') + '\n');
await browser.close();
