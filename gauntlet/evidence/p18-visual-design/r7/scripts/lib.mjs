import { createRequire } from 'module';
const require = createRequire('/home/shan/critic/p18-visual-design-r7/gauntlet/compare/package.json');
export const { chromium } = require('playwright-core');
export const BASE = process.env.BASE || 'http://localhost:21850';
export const EXE = process.env.HOME + '/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome';
export async function browser() { return chromium.launch({ executablePath: EXE, headless: true }); }
export async function signIn(page, email, password = 'Demo-Pass-2026') {
  await page.goto(BASE + '/');
  await page.locator('input[name="email"]').fill(email);
  await page.locator('input[name="password"]').fill(password);
  await page.keyboard.press('Enter');
  await page.locator('nav').first().waitFor({ timeout: 30000 });
  await page.waitForTimeout(800);
}
export async function measureGrid(page, rows = 25) {
  return page.evaluate((rowsN) => {
    const grid = document.querySelector('table[role=grid]');
    if (!grid) return null;
    const frame = grid.parentElement;
    const heads = [...grid.querySelectorAll('th[data-column]')];
    const cut = []; let cells = 0; let untitled = 0;
    const rtl = getComputedStyle(grid).direction === 'rtl';
    for (const tr of [...grid.querySelectorAll('tbody tr.list-row')].slice(0, rowsN)) {
      for (const td of tr.querySelectorAll('td.list-cell')) {
        cells++;
        for (const el of [td, ...td.querySelectorAll('span,a')]) {
          const box = el.getBoundingClientRect();
          if (box.width === 0 || getComputedStyle(el).visibility === 'hidden' || el.closest('[aria-hidden=true]')) continue;
          if (el.scrollWidth > el.clientWidth + 1) {
            const titled = !!(el.title || el.closest('[title]'));
            if (!titled) untitled++;
            cut.push(`${heads[[...tr.children].indexOf(td) - 1]?.dataset.column ?? '?'}: "${(el.textContent ?? '').trim().slice(0, 60)}" needs ${el.scrollWidth}px has ${el.clientWidth}px${titled ? '' : ' UNTITLED'}`);
            break;
          }
        }
      }
    }
    const widths = heads.map(h => `${h.dataset.column}=${Math.round(h.getBoundingClientRect().width)}`);
    const last = heads[heads.length - 1]?.getBoundingClientRect();
    const edge = frame.getBoundingClientRect();
    const outside = last ? (rtl ? last.left < edge.left - 1 : last.right > edge.right + 1) : false;
    const headCut = heads.filter(h => { const s = h.querySelector('span,button') || h; return s.scrollWidth > s.clientWidth + 1; }).map(h => h.dataset.column);
    return { cells, cutCount: cut.length, untitled, cut, outside, scroll: frame.scrollWidth > frame.clientWidth + 1, frameW: Math.round(edge.width), widths, headCut, rows: grid.querySelectorAll('tbody tr.list-row').length };
  }, rows);
}
