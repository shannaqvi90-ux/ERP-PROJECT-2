// r9 critic: the audit log's Fields filter by keyboard: does it offer the workspace's custom fields, and does choosing one narrow the log? node fields.mjs <en|ar> [shot]
import { open, OUT, txt } from './common.mjs';
const [lang, shot] = process.argv.slice(2);
const { browser, page, errors } = await open(lang);
const reqs = []; page.on('request', r => { const u = decodeURIComponent(r.url()); if (u.includes('/api/audit/log')) reqs.push(u.replace(/^https?:\/\/[^/]+/, '')); });
await page.keyboard.press('g'); await page.keyboard.press('l');
await page.waitForSelector('[role="grid"] [role="row"] >> nth=3', { timeout: 30000 });
console.log('dir', await page.evaluate(() => document.documentElement.dir), 'title', txt(await page.locator('h1').first().innerText()));
const head = page.locator(`[aria-label$=" ${lang === 'ar' ? 'الحقول' : 'Fields'}"]`).first();
console.log('column button', await head.getAttribute('aria-label'));
await head.focus(); await page.keyboard.press('Enter'); await page.waitForTimeout(300);
console.log('menu', txt(await page.locator('[role=menu]').innerText().catch(() => '(none)')).slice(0, 200));
await page.keyboard.press('Enter'); await page.waitForSelector('[role="dialog"]');
const labels = (await page.locator('[role="dialog"] label').allInnerTexts()).map(s => s.trim());
console.log(labels.length, 'choices; custom:', JSON.stringify(labels.filter(l => /segment|review|partner|manager|Text value|شريحة|مراجعة|شريك|مدير|القيمة النصية/i.test(l))));
const inputs = await page.locator('[role="dialog"] input').evaluateAll(es => es.slice(0, 4).map(e => `${e.type}|${e.getAttribute('role')}|${e.getAttribute('placeholder')}|${e.getAttribute('aria-label')}`));
console.log('dialog inputs', JSON.stringify(inputs));
// Find the Customer segment choice by keyboard: focus the dialog's first input, type to narrow if it is a text box, else Tab to the choice.
const seg = lang === 'ar' ? 'شريحة العميل' : 'Customer segment';
const first = page.locator('[role="dialog"] input').first();
await first.focus();
if (await first.evaluate(e => e.type === 'text' || e.type === 'search')) { await page.keyboard.type(seg.slice(0, 6), { delay: 40 }); await page.waitForTimeout(400); }
let tabs = 0;
for (; tabs < 400; tabs++) {
  const f = await page.evaluate(() => { const a = document.activeElement; const l = a?.closest('label') || (a?.id && document.querySelector(`label[for="${a.id}"]`)); return (l?.innerText || a?.getAttribute('aria-label') || '').trim(); });
  if (f.startsWith(seg)) break;
  await page.keyboard.press('Tab');
}
console.log('tabs to the choice', tabs);
await page.keyboard.press('Space'); await page.waitForTimeout(200);
await page.locator('[role="dialog"] button[type=submit]').focus(); const t0 = Date.now(); const net = []; page.on('requestfinished', async r => { const tm = r.timing(); net.push(`${Date.now() - t0}ms done ${r.method()} ${decodeURIComponent(r.url()).replace(/^https?:\/\/[^/]+/, '').slice(0, 150)} (resp ${Math.round(tm.responseEnd)}ms)`); }); await page.keyboard.press('Enter');
let settled = -1; for (let i = 0; i < 200; i++) { const t = await page.locator('main').innerText(); if (/\b2 changes|تغييران|2 تغيير/.test(t) && !/Loading…|جارٍ التحميل/.test(await page.locator('[role="grid"]').innerText())) { settled = Date.now() - t0; break; } await page.waitForTimeout(100); }
console.log(net.join('\n')); console.log('ms from Enter to the 2 rows shown', settled, 'load', (await import('node:fs')).readFileSync('/proc/loadavg','utf8').trim());
console.log('last log request', reqs.at(-1));
const rows = await page.locator('[role="grid"] [role="row"]').allInnerTexts();
console.log('rows', rows.length - 1); for (const r of rows.slice(1, 4)) console.log('  ', txt(r).slice(0, 240));
console.log('count text', txt(await page.locator('main').innerText()).match(/[\d,٬٠-٩]+\s*(changes|تغيير[اتً]*)/)?.[0]);
if (shot) await page.screenshot({ path: `${OUT}/${shot}.jpg`, type: 'jpeg', quality: 60 });
console.log('errors', JSON.stringify(errors));
await browser.close();
