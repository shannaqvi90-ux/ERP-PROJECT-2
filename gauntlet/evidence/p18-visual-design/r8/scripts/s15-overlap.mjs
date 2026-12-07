// Every visible input/select/textarea on every nav screen, its first record and its new-record form (Alt+N):
// does any other visible element (not the field) paint over the field's text area? Text area = the box less padding,
// and for inputs, the part actually holding the text (measured by canvas, honouring text-align and direction).
import { browser, signIn, BASE } from './lib.mjs';
const b = await browser();
const probe = () => {
  const out = []; let fields = 0;
  for (const el of document.querySelectorAll('input:not([type=checkbox]):not([type=radio]):not([type=hidden]):not([type=file]), select, textarea')) {
    const r = el.getBoundingClientRect(); if (r.width < 8 || r.height < 8) continue;
    const cs = getComputedStyle(el); if (cs.visibility === 'hidden' || cs.opacity === '0') continue;
    if (r.bottom < 0 || r.top > innerHeight || r.right < 0 || r.left > innerWidth) continue;
    fields++;
    const text = el.tagName === 'SELECT' ? (el.selectedOptions[0]?.textContent ?? '') : (el.value || el.placeholder || '');
    if (!text) continue;
    const c = document.createElement('canvas').getContext('2d'); c.font = `${cs.fontWeight} ${cs.fontSize} ${cs.fontFamily}`;
    const w = Math.min(c.measureText(text).width, r.width);
    const pl = parseFloat(cs.paddingLeft) + parseFloat(cs.borderLeftWidth), pr = parseFloat(cs.paddingRight) + parseFloat(cs.borderRightWidth);
    const inner0 = r.left + pl, inner1 = r.right - pr;
    let ta = cs.textAlign; const ltr = cs.direction === 'ltr';
    if (ta === 'start') ta = ltr ? 'left' : 'right'; if (ta === 'end') ta = ltr ? 'right' : 'left';
    let x0, x1; if (ta === 'right') { x1 = inner1; x0 = Math.max(inner0, inner1 - w); } else if (ta === 'center') { const m = (inner0 + inner1) / 2; x0 = m - w / 2; x1 = m + w / 2; } else { x0 = inner0; x1 = Math.min(inner1, inner0 + w); }
    const y = r.top + r.height / 2; const hits = new Set();
    for (let x = Math.ceil(x0) + 1; x < x1 - 1; x += 3) {
      const top = document.elementFromPoint(x, y); if (!top || top === el || el.contains(top)) continue;
      if (top.closest('[role=dialog],[role=listbox],[role=menu],.popover') && !top.closest('[role=dialog],[role=listbox],[role=menu],.popover').contains(el)) continue;
      hits.add(`${top.tagName.toLowerCase()}.${(top.className?.baseVal ?? top.className ?? '').toString().split(' ')[0]}`);
    }
    if (hits.size) out.push(`${el.tagName.toLowerCase()}[${el.name || el.getAttribute('aria-label') || el.placeholder?.slice(0,20) || ''}] "${text.slice(0, 25)}" covered by ${[...hits].join(',')}`);
  }
  return { fields, out };
};
for (const lang of ['ar', 'en']) {
  const ctx = await b.newContext({ viewport: { width: 1440, height: 900 } }); const page = await ctx.newPage();
  const errs = []; page.on('pageerror', e => errs.push(String(e))); page.on('response', r => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  await signIn(page, lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
  const paths = await page.evaluate(() => [...new Set([...document.querySelectorAll("nav a[href^='/']")].map(a => a.getAttribute('href')))]);
  let total = 0;
  for (const p of paths) {
    await page.goto(BASE + p); await page.waitForTimeout(2200);
    let r = await page.evaluate(probe); total += r.fields; if (r.out.length) console.log(lang, p, 'screen', JSON.stringify(r.out));
    const row = page.locator('tbody tr.list-row').first();
    if (await row.count()) { await row.click(); await page.waitForTimeout(1800); r = await page.evaluate(probe); total += r.fields; if (r.out.length) console.log(lang, p, 'record', JSON.stringify(r.out));
      for (const tab of await page.locator('[role=tablist] [role=tab]').all()) { await tab.click().catch(()=>{}); await page.waitForTimeout(500); r = await page.evaluate(probe); total += r.fields; if (r.out.length) console.log(lang, p, 'tab', await tab.innerText().catch(()=>'' ), JSON.stringify(r.out)); }
      await page.keyboard.press('Escape'); await page.waitForTimeout(300); }
    await page.goto(BASE + p); await page.waitForTimeout(1500); await page.keyboard.press('Alt+n'); await page.waitForTimeout(1500);
    r = await page.evaluate(probe); total += r.fields; if (r.out.length) console.log(lang, p, 'new', JSON.stringify(r.out));
  }
  console.log(lang, 'fields probed', total, 'errors', JSON.stringify(errs));
  await ctx.close();
}
await b.close();
