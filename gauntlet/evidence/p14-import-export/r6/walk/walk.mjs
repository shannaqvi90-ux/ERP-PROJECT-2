// Critic p14 r6 keyboard walk: full export screen and import dialog, English and Arabic.
import { chromium } from '/home/shan/critic/p14-import-export-r6/gauntlet/compare/node_modules/playwright-core/index.mjs';
import fs from 'node:fs';
const B = 'http://localhost:21450';
const OUT = '/home/shan/evidence-staging/p14-import-export/r6';
const lang = process.argv[2] || 'en';
const email = lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example';
const log = (...a) => { const s = a.join(' '); console.log(s); fs.appendFileSync(`${OUT}/walk/walk-${lang}.out`, s + '\n'); };
fs.writeFileSync(`${OUT}/walk/walk-${lang}.out`, '');
const browser = await chromium.launch({ executablePath: '/home/shan/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome' });
const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, acceptDownloads: true, locale: lang === 'ar' ? 'ar-AE' : 'en-GB' });
const page = await ctx.newPage();
const errors = [];
page.on('response', r => { if (r.status() >= 500) errors.push(`${r.status()} ${r.url()}`); });
page.on('pageerror', e => errors.push('pageerror ' + e.message));
await page.goto(B + '/');
await page.locator('input[name="email"]').waitFor();
await page.locator('input[name="email"]').focus();
await page.keyboard.type(email); await page.keyboard.press('Tab'); await page.keyboard.type('Demo-Pass-2026'); await page.keyboard.press('Enter');
await page.waitForTimeout(2500);
log('dir', await page.evaluate(() => document.documentElement.dir), 'lang', await page.evaluate(() => document.documentElement.lang));
// Reach the full export screen by keyboard: Ctrl+K, type, Enter.
await page.keyboard.press('Control+KeyK');
await page.waitForTimeout(500);
await page.keyboard.type(lang === 'ar' ? 'تصدير كامل' : 'full export');
await page.waitForTimeout(800);
const options = await page.locator('[role="option"]').allInnerTexts().catch(() => []);
log('palette options', JSON.stringify(options.slice(0, 8)));
await page.keyboard.press('Enter');
await page.waitForTimeout(1500);
log('url after palette', page.url());
if (!page.url().includes('/importexport/exports')) { await page.goto(B + '/importexport/exports'); await page.waitForTimeout(1500); log('fell back to URL'); }
await page.screenshot({ path: `${OUT}/0${lang === 'ar' ? 2 : 1}-${lang}-full-export-screen.jpg`, type: 'jpeg', quality: 60 });
log('native selects', await page.locator('main select').count(), 'command bar', await page.locator('main [role="toolbar"], main .command-bar').count());
// Alt+N starts an export; watch what the screen says while it is written.
const before = await page.locator('main tbody tr').count();
await page.keyboard.press('Alt+KeyN');
const seen = new Set();
const t0 = Date.now();
for (let i = 0; i < 200; i++) {
  const n = await page.locator('main tbody tr').count();
  const first = await page.locator('main tbody tr').first().innerText().catch(() => '');
  const busy = await page.locator('main [role="progressbar"], main progress').count();
  seen.add(`rows ${n} first: ${first.replace(/\t/g, ' / ')} progressbars ${busy}`);
  if (n > before && /Ready|جاهز/.test(first)) break;
  await page.waitForTimeout(500);
}
log('seconds to ready', (Date.now() - t0) / 1000);
if (lang === 'en') await page.screenshot({ path: `${OUT}/walk/en-while-writing.jpg`, type: 'jpeg', quality: 50 });
log('states seen while writing:'); for (const s of seen) log('  ', s);
await page.screenshot({ path: `${OUT}/0${lang === 'ar' ? 4 : 3}-${lang}-full-export-ready.jpg`, type: 'jpeg', quality: 60 });
// Download by keyboard: Tab to the first Download button and Enter.
const dl = page.waitForEvent('download', { timeout: 60000 }).catch(e => null);
let found = false;
for (let i = 0; i < 30; i++) {
  await page.keyboard.press('Tab');
  const txt = await page.evaluate(() => document.activeElement?.textContent || '');
  if (/Download|تنزيل/.test(txt)) { found = true; log('focused', txt.trim()); break; }
}
if (found) { await page.keyboard.press('Enter'); const d = await dl; if (d) { const p = `${OUT}/walk/export-${lang}.zip`; await d.saveAs(p); log('downloaded', d.suggestedFilename(), fs.statSync(p).size); } else log('no download event'); }
else log('no Download button reached by Tab');
const rows = await page.locator('main tbody tr').allInnerTexts();
log('export rows', JSON.stringify(rows.slice(0, 4)));
log('server errors', JSON.stringify(errors));
await browser.close();
