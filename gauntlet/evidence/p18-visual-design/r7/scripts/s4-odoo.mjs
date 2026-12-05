// Read-only measurements on the shared Odoo reference: cut cells, sideways scroll, search placeholder.
import { browser } from './lib.mjs';
const O = 'http://localhost:8069';
const b = await browser();
const SHOT = '/home/shan/evidence-staging/p18-visual-design/r7/';
const lists = { contacts: '/odoo/action-base.action_partner_form?view_type=list', users: '/odoo/action-base.action_res_users', companies: '/odoo/action-base.action_res_company_form', currencies: '/odoo/action-base.action_currency_form', sequences: '/odoo/action-base.ir_sequence_form?debug=1' };
for (const [login, lang] of [['admin', 'en'], ['arabic.reporter', 'ar']]) for (const w of [1366, 1440]) {
  const ctx = await b.newContext({ viewport: { width: w, height: 900 } }); const page = await ctx.newPage();
  await page.goto(O + '/web/login'); await page.fill('input[name=login]', login); await page.fill('input[name=password]', login); await page.keyboard.press('Enter');
  await page.waitForURL(/odoo|web/, { timeout: 30000 }); await page.waitForTimeout(2000);
  for (const [name, url] of Object.entries(lists)) {
    await page.goto(O + url); const ok = await page.locator('.o_list_table tbody tr.o_data_row').first().waitFor({ timeout: 20000 }).then(() => true, () => false);
    await page.waitForTimeout(1500);
    if (!ok) { console.log(login, w, name, 'no list'); continue; }
    const r = await page.evaluate(() => {
      const cut = []; let cells = 0;
      for (const tr of [...document.querySelectorAll('.o_list_table tbody tr.o_data_row')].slice(0, 25)) for (const td of tr.querySelectorAll('td.o_data_cell')) {
        cells++; for (const el of [td, ...td.querySelectorAll('span,a,div')]) { if (el.getBoundingClientRect().width === 0) continue; if (el.scrollWidth > el.clientWidth + 1) { cut.push((td.getAttribute('name') || '?') + ': ' + td.textContent.trim().slice(0, 40) + (el.title || td.title ? ' (titled)' : '')); break; } }
      }
      const fr = document.querySelector('.o_list_renderer'); const inp = document.querySelector('.o_searchview_input');
      let ph = null; if (inp) { const c = document.createElement('canvas').getContext('2d'); const cs = getComputedStyle(inp); c.font = `${cs.fontWeight} ${cs.fontSize} ${cs.fontFamily}`; ph = { ph: inp.placeholder, need: Math.round(c.measureText(inp.placeholder).width), box: inp.clientWidth }; }
      return { cells, cut: cut.length, sample: cut.slice(0, 4), scroll: fr ? fr.scrollWidth > fr.clientWidth + 1 : null, ph };
    });
    console.log(login, w, name, JSON.stringify(r));
    if (w === 1440 && (name === 'users' && lang === 'en' || name === 'contacts' && lang === 'ar')) await page.screenshot({ path: SHOT + `ref-${name}-${lang}-1440.jpg`, type: 'jpeg', quality: 65 });
  }
  await ctx.close();
}
await b.close();
