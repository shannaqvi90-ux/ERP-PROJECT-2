// Critic r9 keyboard walk of document numbering, EN or AR. Usage: node walk.mjs en|ar
import { chromium } from 'playwright-core';
import fs from 'node:fs';

const lang = process.argv[2] ?? 'en';
const base = 'http://localhost:21050';
const out = '/home/shan/evidence-staging/p10-numbering/r9';
const user = lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example';
const log = [];
const errors = [];
const say = (s) => { log.push(s); console.log(s); };

const browser = await chromium.launch();
const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: lang === 'ar' ? 'ar-AE' : 'en-GB', timezoneId: 'Asia/Dubai' });
await context.grantPermissions(['clipboard-read', 'clipboard-write'], { origin: base });
const page = await context.newPage();
page.on('pageerror', (e) => errors.push('pageerror ' + e.message));
page.on('response', (r) => { if (r.status() >= 500) errors.push(`${r.status()} ${r.url()}`); });
const shot = async (name) => { await page.screenshot({ path: `${out}/${name}.jpg`, type: 'jpeg', quality: 70 }); say(`shot ${name}`); };
const focused = async () => page.evaluate(() => { const a = document.activeElement; return a ? `${a.tagName.toLowerCase()}[name=${a.getAttribute('name') ?? ''}] aria=${a.getAttribute('aria-label') ?? ''} text=${(a.textContent ?? '').trim().slice(0, 40)}` : 'none'; });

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

  await page.keyboard.press('/');
  say(`after / focus: ${await focused()}`);
  await page.keyboard.type(lang === 'ar' ? 'أمر شراء' : 'purchase order');
  await page.waitForTimeout(1200);
  const rows = await page.locator('table[role=grid] tbody tr').allInnerTexts();
  say(`search rows (${rows.length}): ${rows.slice(0, 5).map((r) => r.replace(/\s+/g, ' ')).join(' | ')}`);
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('Enter');
  await page.locator('.list-record').waitFor();
  await page.waitForTimeout(600);
  say(`opened; focus: ${await focused()}`);
  const next = page.getByTestId('next-number');
  say(`next-number before: ${await next.textContent()}`);
  // Prefix: type a yearly pattern
  await page.keyboard.press('Control+a');
  await page.keyboard.type('PO-{YYYY}-');
  await page.keyboard.press('Tab');
  say(`tab1 focus: ${await focused()}`);
  await page.keyboard.press('Control+a');
  await page.keyboard.type('6');
  await page.keyboard.press('Tab');
  say(`tab2 focus: ${await focused()}`);
  await page.keyboard.press('Tab');
  say(`tab3 focus: ${await focused()}`);
  const resetBefore = await page.evaluate(() => document.activeElement?.value ?? document.activeElement?.textContent);
  say(`reset field value: ${resetBefore}`);
  await page.waitForTimeout(400);
  say(`next-number after edits: ${await next.textContent()}`);
  say(`preview: ${(await page.locator('.nb-preview').innerText()).replace(/\s+/g, ' ')}`);
  await shot(`w-${lang}-02-edit-yearly`);

  // Copy the preview's next number as a user would (select the preview line, Ctrl+C) and read the clipboard.
  const copied = await page.evaluate(async () => {
    const el = document.querySelector('[data-testid="next-number"]');
    const range = document.createRange();
    range.selectNodeContents(el);
    const sel = window.getSelection(); sel.removeAllRanges(); sel.addRange(range);
    return true;
  });
  await page.keyboard.press('Control+c');
  const clip = await page.evaluate(() => navigator.clipboard.readText());
  say(`copied next-number: ${JSON.stringify(clip)} hasInvisible=${/[⁠⁦-⁩]/.test(clip)}`);
  const previewSentence = page.locator('.nb-preview p').first();
  await page.evaluate(() => { const p = document.querySelector('.nb-preview p'); if (p) { const r = document.createRange(); r.selectNodeContents(p); const s = window.getSelection(); s.removeAllRanges(); s.addRange(r); } });
  await page.keyboard.press('Control+c');
  const clip2 = await page.evaluate(() => navigator.clipboard.readText());
  say(`copied preview sentence: ${JSON.stringify(clip2)} hasInvisible=${/[⁠⁦-⁩]/.test(clip2)}`);
  await page.evaluate(() => window.getSelection().removeAllRanges());

  // back to the form: focus the prefix field, then save with Ctrl+S
  await page.locator('.list-record input[name="prefix"]').focus();
  await page.keyboard.press('Control+s');
  await page.waitForTimeout(1500);
  say(`after Ctrl+S: ${(await page.locator('.list-record').innerText()).split('\n').slice(0, 6).join(' / ')}`);
  await shot(`w-${lang}-03-saved`);
  await page.keyboard.press('Alt+y');
  await page.waitForTimeout(1200);
  say(`after Alt+Y focus: ${await focused()}`);
  await shot(`w-${lang}-04-history`);
  const hist = await page.locator('.list-record').innerText();
  const idx = hist.search(/History|السجل|التاريخ/);
  say(`history text: ${hist.slice(Math.max(0, idx), idx + 900).replace(/\n+/g, ' | ')}`);
  const recent = await page.locator('.list-record').innerText();
  const ri = recent.search(/Last numbers|آخر الأرقام/);
  say(`recent: ${recent.slice(Math.max(0, ri), ri + 400).replace(/\n+/g, ' | ')}`);
} catch (e) {
  errors.push('script ' + e.message.split('\n')[0]);
  await shot(`w-${lang}-error`);
}
say(`errors: ${errors.length ? errors.join(' ; ') : 'none'}`);
fs.mkdirSync(`${out}/browser`, { recursive: true });
fs.writeFileSync(`${out}/browser/walk-${lang}.txt`, log.join('\n') + '\n');
await browser.close();
