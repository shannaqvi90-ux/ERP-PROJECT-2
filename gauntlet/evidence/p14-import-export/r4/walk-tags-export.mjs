// Critic p14 r4: keyboard walk of the Tags filter pick list and the list export, in English and in Arabic.
// Run from gauntlet/compare (for playwright-core): node <this> ; BASE defaults to the critic demo.
import { chromium } from '/home/shan/critic/p14-import-export-r4/gauntlet/compare/node_modules/playwright-core/index.mjs';
import fs from 'node:fs';
const BASE = process.env.BASE || 'http://localhost:21450';
const OUT = '/home/shan/evidence-staging/p14-import-export/r4';
const exe = fs.readdirSync(process.env.HOME + '/.cache/ms-playwright').filter(d => d.startsWith('chromium-')).map(d => `${process.env.HOME}/.cache/ms-playwright/${d}/chrome-linux64/chrome`)[0];
const browser = await chromium.launch({ executablePath: exe });
const log = (...a) => console.log(...a);

async function walk(lang, email, shotPrefix) {
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, acceptDownloads: true, locale: lang === 'ar' ? 'ar-AE' : 'en-GB' });
  const page = await ctx.newPage();
  page.on('response', r => { if (r.status() >= 500) log(lang, 'SERVER ERROR', r.status(), r.url()); });
  page.on('pageerror', e => log(lang, 'PAGE ERROR', e.message));
  await page.goto(BASE + '/');
  await page.locator('input[name="email"]:focus').waitFor();
  await page.keyboard.type(email);
  await page.keyboard.press('Tab');
  await page.keyboard.type('Demo-Pass-2026');
  await page.keyboard.press('Enter');
  await page.locator('nav').first().waitFor();
  await page.goto(BASE + '/contacts/contacts');
  const grid = page.locator('table[role=grid]');
  await grid.waitFor();
  const before = await grid.getAttribute('aria-rowcount');
  // Keyboard: focus the Tags column's options button, open it with Enter, choose Filter... with the arrows.
  const tagsHeader = lang === 'ar' ? /الوسوم|العلامات/ : /Tags/;
  const optionsButtons = page.locator('table[role=grid] thead button[aria-haspopup], table[role=grid] thead button[aria-label]');
  const names = await optionsButtons.evaluateAll(bs => bs.map(b => b.getAttribute('aria-label')));
  log(lang, 'header buttons', JSON.stringify(names.filter(Boolean).slice(0, 30)));
  const btn = optionsButtons.filter({ has: page.locator(':scope') }).and(page.locator(`[aria-label*="${lang === 'ar' ? '' : 'Tags'}"]`));
  let target = null;
  for (let i = 0; i < names.length; i++) { if (names[i] && tagsHeader.test(names[i])) { target = optionsButtons.nth(i); break; } }
  if (!target) { log(lang, 'no Tags options button found'); await page.screenshot({ path: `${OUT}/${shotPrefix}-no-tags.jpg`, type: 'jpeg', quality: 60 }); await ctx.close(); return; }
  await target.focus();
  await page.keyboard.press('Enter');
  const menu = page.getByRole('menu');
  await menu.waitFor();
  const items = await page.getByRole('menuitem').allTextContents();
  log(lang, 'menu items', JSON.stringify(items));
  // Arrow to the filter item and press Enter.
  const filterIndex = items.findIndex(t => /Filter|تصفية|فلتر/.test(t));
  const focusedText = async () => page.evaluate(() => document.activeElement?.textContent?.trim().slice(0, 60));
  for (let i = 0; i < 6 && !(/Filter|تصفية|فلتر/.test(await focusedText() || '')); i++) await page.keyboard.press('ArrowDown');
  log(lang, 'focused before Enter:', await focusedText(), 'filter item index', filterIndex);
  await page.keyboard.press('Enter');
  const listbox = page.getByRole('listbox');
  await listbox.waitFor({ timeout: 10000 });
  const choices = await listbox.getByRole('button').allTextContents();
  log(lang, 'tag choices offered', choices.length, JSON.stringify(choices.slice(0, 12)));
  log(lang, 'focused in editor:', await page.evaluate(() => `${document.activeElement?.tagName} ${document.activeElement?.getAttribute('aria-label') || ''} ${document.activeElement?.getAttribute('placeholder') || ''}`));
  // Narrow by typing, then reach the choice with Tab/arrows and press Enter.
  await page.keyboard.type('Gov');
  await page.waitForTimeout(300);
  const narrowed = await listbox.getByRole('button').allTextContents();
  log(lang, 'after typing Gov', JSON.stringify(narrowed.slice(0, 10)));
  await page.screenshot({ path: `${OUT}/${shotPrefix}-tags-pick-list.jpg`, type: 'jpeg', quality: 60 });
  let reached = false;
  for (let i = 0; i < 6; i++) {
    const t = await focusedText();
    if (t === 'Government') { reached = true; break; }
    await page.keyboard.press(i < 1 ? 'ArrowDown' : 'Tab');
  }
  log(lang, 'reached the Government choice by keyboard:', reached, 'focused', await focusedText());
  await page.keyboard.press('Enter');
  await page.waitForFunction(b => document.querySelector('table[role=grid]')?.getAttribute('aria-rowcount') !== b, before, { timeout: 15000 }).catch(() => {});
  const after = await grid.getAttribute('aria-rowcount');
  log(lang, 'rows before', before, 'after', after);
  await page.screenshot({ path: `${OUT}/${shotPrefix}-tags-filtered.jpg`, type: 'jpeg', quality: 60 });
  // Export with the current filter: the Print or export menu, by keyboard.
  const exportButton = page.getByRole('button', { name: lang === 'ar' ? /طباعة|تصدير/ : /Print or export/ }).first();
  await exportButton.focus();
  await page.keyboard.press('Enter');
  const exportItems = await page.getByRole('menuitem').allTextContents();
  log(lang, 'export menu', JSON.stringify(exportItems));
  const csvIndex = exportItems.findIndex(t => /CSV/.test(t));
  for (let i = 0; i < 10 && !/CSV/.test(await focusedText() || ''); i++) await page.keyboard.press('ArrowDown');
  const [download] = await Promise.all([page.waitForEvent('download', { timeout: 60000 }), page.keyboard.press('Enter')]);
  const file = `${OUT}/${shotPrefix}-filtered-export.csv`;
  await download.saveAs(file);
  const text = fs.readFileSync(file, 'utf8');
  const lines = text.split(/\r?\n/).filter(l => l.trim());
  log(lang, 'csv', download.suggestedFilename(), 'data rows', lines.length - 1, 'header', lines[0], 'csv item index', csvIndex);
  await ctx.close();
}

await walk('en', 'admin@alnoor.example', 'w-en');
await walk('ar', 'admin.ar@alnoor.example', 'w-ar');
await browser.close();
