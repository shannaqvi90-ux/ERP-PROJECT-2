import { chromium } from 'playwright-core';
import fs from 'node:fs';
const [,, lang, login, fmt] = process.argv;
const B = 'http://localhost:21450';
const S = '/home/shan/evidence-staging/p14-import-export/r8';
const shot = async (page, name) => { await page.screenshot({ path: `${S}/${name}.jpg`, type: 'jpeg', quality: 60 }); console.log('shot', name); };
const log = (...a) => console.log(new Date().toISOString().slice(11, 19), ...a);
const exe = fs.readdirSync(process.env.HOME + '/.cache/ms-playwright').filter(d => /^chromium-\d+$/.test(d))[0];
const browser = await chromium.launch({ executablePath: `${process.env.HOME}/.cache/ms-playwright/${exe}/chrome-linux64/chrome` });
const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, acceptDownloads: true });
const page = await ctx.newPage();
const bad = []; page.on('response', r => { if (r.status() >= 500) bad.push(`${r.status()} ${r.url()}`); });
page.on('pageerror', e => bad.push('pageerror ' + e.message));
await page.goto(B + '/');
await page.locator('input[name="email"]:focus').waitFor();
await page.keyboard.type(login); await page.keyboard.press('Enter');
await page.locator('input[type="password"]:focus').waitFor();
await page.keyboard.type('Demo-Pass-2026'); await page.keyboard.press('Enter');
await page.waitForTimeout(2500);
await page.keyboard.press('g'); await page.keyboard.press('e');
await page.waitForURL(/importexport\/exports/); await page.waitForTimeout(1500);
log('url', page.url(), 'native selects', await page.locator('section.ie-page select').count(), 'command bar', await page.locator('[class*="command-bar"], [role="toolbar"]').count());
log('rows before', JSON.stringify(await page.$$eval('[data-testid="exports-table"] tbody tr', rs => rs.map(r => r.innerText.replace(/\s+/g, ' ')))));
await shot(page, `x-${lang}-exports-screen`);
if (fmt === 'json') { const s = page.locator('section.ie-page select'); await s.focus(); await page.keyboard.press('ArrowDown'); }
await page.keyboard.press('Alt+n');
const seen = new Set();
const t0 = Date.now();
let shotProgress = false;
while (Date.now() - t0 < 900000) {
  await page.waitForTimeout(1000);
  const first = await page.$eval('[data-testid="exports-table"] tbody tr', r => r.innerText.replace(/\s+/g, ' ')).catch(() => '');
  if (!seen.has(first)) { seen.add(first); log('row:', first); }
  if (!shotProgress && await page.locator('[data-testid="export-progress"]').count()) { await shot(page, `x-${lang}-export-progress`); shotProgress = true; }
  if (await page.locator('[data-testid="exports-table"] tbody tr').first().locator('[data-testid="export-download"]').count()) break;
  if (/Failed|فشل/.test(first)) break;
}
await shot(page, `x-${lang}-export-ready`);
const btn = page.locator('[data-testid="exports-table"] tbody tr').first().locator('[data-testid="export-download"]');
if (await btn.count()) {
  await btn.focus();
  const [dl] = await Promise.all([page.waitForEvent('download', { timeout: 600000 }), page.keyboard.press('Enter')]);
  const p = `/home/shan/critic/p14-r8-tools/export-${lang}-${fmt}.zip`; await dl.saveAs(p);
  log('downloaded', dl.suggestedFilename(), fs.statSync(p).size, 'bytes ->', p);
}
log('5xx/pageerrors:', JSON.stringify(bad));
await browser.close();
