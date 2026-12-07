// Critic p11 r5 browser walk: keyboard use of a record's files in English and Arabic.
import { chromium } from 'playwright-core';
import fs from 'fs';
const BASE = process.env.BASE || 'http://localhost:21170';
const OUT = '/home/shan/evidence-staging/p11-attachments/r5';
const exe = `${process.env.HOME}/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome`;
const lang = process.argv[2] || 'en';
const email = lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example';
const browser = await chromium.launch({ executablePath: exe });
const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, acceptDownloads: true });
const page = await ctx.newPage();
const errors = []; const fails = [];
page.on('pageerror', e => errors.push(String(e)));
page.on('response', r => { if (r.status() >= 500) fails.push(`${r.status()} ${r.url()}`); });
const log = (...a) => console.log(lang, ...a);
const shot = (n) => page.screenshot({ path: `${OUT}/${n}.jpg`, type: 'jpeg', quality: 60 });
await page.goto(BASE + '/');
await page.locator('input[type=email], input[name=email], input[autocomplete=username]').first().fill(email);
await page.keyboard.press('Enter');
await page.locator('input[type=password]').first().waitFor();
await page.locator('input[type=password]').first().fill('Demo-Pass-2026');
await page.keyboard.press('Enter');
await page.waitForLoadState('networkidle');
log('dir', await page.evaluate(() => document.documentElement.dir), 'lang', await page.evaluate(() => document.documentElement.lang));
// Go to contacts by keyboard: G then O
await page.locator('body').press('Escape');
await page.keyboard.press('g'); await page.keyboard.press('o');
await page.waitForURL(/contacts/);
await page.waitForTimeout(800);
await page.keyboard.type('c-demo-1');
await page.waitForTimeout(1500);
await page.keyboard.press('Enter');
const section = page.locator('[data-testid="attachments"]');
await section.waitFor({ timeout: 15000 });
log('url', page.url());
await page.waitForTimeout(1200);
// Alt+A to the files
await page.keyboard.press('Alt+a');
await page.waitForTimeout(500);
log('focused after Alt+A', await page.evaluate(() => document.activeElement?.outerHTML.slice(0, 120)));
log('heading', await section.getByRole('heading').first().innerText());
const stem = `crit-${lang}-${Date.now() % 100000}`;
// Several files at once through the chooser opened by keyboard (Enter on Add files)
const add = section.locator('button').filter({ hasText: lang === 'ar' ? /إضافة|أضف/ : /Add files/ }).first();
log('add buttons', await section.locator('button').allInnerTexts());
const [chooser] = await Promise.all([page.waitForEvent('filechooser'), page.keyboard.press('Enter')]);
log('chooser multiple', chooser.isMultiple());
const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==', 'base64');
const pdf = Buffer.from('%PDF-1.4\n1 0 obj\n<< /Type /Catalog >>\nendobj\ntrailer\n<< /Root 1 0 R >>\n%%EOF\n');
const arName = lang === 'ar' ? 'رخصة تجارية' : 'trade licence';
await chooser.setFiles([
  { name: `${stem}-seal.png`, mimeType: 'image/png', buffer: png },
  { name: `${stem}-${arName}.pdf`, mimeType: 'application/pdf', buffer: pdf },
  { name: `${stem}-notes.txt`, mimeType: 'text/plain', buffer: Buffer.from('Delivery to Jebel Ali gate 4\nتسليم إلى بوابة جبل علي ٤\n') },
]);
await page.waitForTimeout(2500);
const rows = section.locator('table tbody tr');
log('rows after upload', await rows.count(), 'with stem', await rows.filter({ hasText: stem }).count());
const scroll = await page.evaluate(() => ({ y: window.scrollY, h: document.documentElement.scrollHeight, vh: innerHeight }));
log('window scroll after upload', JSON.stringify(scroll));
await shot(`${lang}-files-after-keyboard-upload`);
// Drag and drop two files
const dt = await page.evaluateHandle(({ stem }) => {
  const d = new DataTransfer();
  d.items.add(new File(['drop one'], `${stem}-drop1.txt`, { type: 'text/plain' }));
  d.items.add(new File(['drop two'], `${stem}-drop2.csv`, { type: 'text/csv' }));
  return d;
}, { stem });
await section.dispatchEvent('dragenter', { dataTransfer: dt });
await section.dispatchEvent('dragover', { dataTransfer: dt });
await section.dispatchEvent('drop', { dataTransfer: dt });
await page.waitForTimeout(2500);
log('rows with stem after drop', await rows.filter({ hasText: stem }).count());
// Preview the PNG by keyboard
const prev = section.getByRole('button', { name: new RegExp(`${stem}-seal.png`) }).first();
await prev.focus(); await page.keyboard.press('Enter');
await page.waitForTimeout(1000);
const dlg = page.getByRole('dialog');
log('preview dialog visible', await dlg.isVisible(), 'img', await dlg.locator('img').count(), 'iframe/object', await dlg.locator('iframe,object,embed').count());
await shot(`${lang}-preview-image`);
await page.keyboard.press(lang === 'ar' ? 'ArrowLeft' : 'ArrowRight');
await page.waitForTimeout(1200);
log('after next arrow, dialog text', (await dlg.innerText()).slice(0, 120).replace(/\n/g, ' | '));
await shot(`${lang}-preview-next`);
await page.keyboard.press('Escape');
await page.waitForTimeout(400);
log('focus after Escape', await page.evaluate(() => document.activeElement?.getAttribute('aria-label') || document.activeElement?.tagName));
// Download the text by keyboard
const dl = section.getByRole('link', { name: new RegExp(`${stem}-notes.txt`) }).first();
await dl.focus();
const [download] = await Promise.all([page.waitForEvent('download', { timeout: 10000 }).catch(() => null), page.keyboard.press('Enter')]);
if (download) { const p = await download.path(); log('download', download.suggestedFilename(), fs.readFileSync(p, 'utf8').includes('Jebel Ali')); } else log('download: none');
// Delete by keyboard with confirm
const del = section.getByRole('button', { name: new RegExp(`${stem}-drop2.csv`) }).filter({ hasText: /Delete|حذف/ }).first();
const delAlt = section.locator(`button[aria-label*="${stem}-drop2.csv"]`).last();
const target = (await del.count()) ? del : delAlt;
await target.focus(); await page.keyboard.press('Enter');
await page.waitForTimeout(600);
const confirm = page.getByRole('alertdialog').or(page.getByRole('dialog'));
log('confirm text', (await confirm.first().innerText().catch(() => '')).slice(0, 160).replace(/\n/g, ' | '));
await shot(`${lang}-delete-confirm`);
log('focused in confirm', await page.evaluate(() => document.activeElement?.innerText));
await page.keyboard.press('Tab');
log('focused after Tab', await page.evaluate(() => document.activeElement?.innerText));
await page.keyboard.press('Enter');
await page.waitForTimeout(1500);
log('rows with stem after delete', await rows.filter({ hasText: stem }).count());
// Record header last-change line
const head = await page.locator('.record-header').first().innerText().catch(() => '');
log('record header', head.replace(/\n/g, ' | ').slice(0, 200));
await page.evaluate(() => window.scrollTo(0, 0));
await shot(`${lang}-record-header-after-file-changes`);
// Paperclip / count button
const clip = page.getByRole('button', { name: lang === 'ar' ? /ملف|ملفات/ : /files?: go to the files/ }).first();
log('paperclip label', await clip.getAttribute('aria-label').catch(() => 'none'));
// clean up test files
for (const r of await page.request.get(`${BASE}/api/attachments/contacts.contacts/${/contacts\/([0-9a-f-]{36})/.exec(page.url())[1]}/files`).then(r => r.json()).then(j => j.items.filter(f => f.name.startsWith(stem)))) {
  await page.request.delete(`${BASE}/api/attachments/contacts.contacts/files/${r.id}`, { headers: { 'X-Erp-Request': '1' } });
}
log('page errors', errors.length, errors.slice(0, 3).join(' || '), '5xx', fails.length, fails.slice(0, 3).join(' '));
await browser.close();
