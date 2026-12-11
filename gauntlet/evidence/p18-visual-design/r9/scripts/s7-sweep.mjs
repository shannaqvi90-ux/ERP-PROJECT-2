import fs from 'fs';
import { browser, signIn, BASE } from './lib.mjs';
const SWEEP = fs.readFileSync(new URL('./sweep.js', import.meta.url), 'utf8');
const O = 'http://localhost:8069';
const b = await browser();
const ours = { contacts: '/contacts/contacts', users: '/identity/users', companies: '/tenancy/companies', currencies: '/currency/currencies', sequences: '/numbering/sequences' };
const odoo = { contacts: '/odoo/action-base.action_partner_form?view_type=list', users: '/odoo/action-base.action_res_users', companies: '/odoo/action-base.action_res_company_form', currencies: '/odoo/action-base.action_currency_form', sequences: '/odoo/action-base.ir_sequence_form?debug=1' };
for (const lang of ['en', 'ar']) for (const w of [1366, 1440]) {
  { const page = await (await b.newContext({ viewport: { width: w, height: 900 } })).newPage();
    await signIn(page, lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
    for (const [n, u] of Object.entries(ours)) { await page.goto(BASE + u); await page.locator('tbody tr.list-row').first().waitFor({ timeout: 15000 }).catch(() => {}); await page.waitForTimeout(2500);
      console.log('ours', lang, w, n, JSON.stringify(await page.evaluate(SWEEP))); }
    // contact form (open first contact)
    await page.goto(BASE + '/contacts/contacts'); await page.locator('tbody tr.list-row').first().waitFor(); await page.locator('tbody tr.list-row').first().click(); await page.waitForTimeout(2500);
    console.log('ours', lang, w, 'contact-open', JSON.stringify(await page.evaluate(SWEEP)));
    await page.context().close(); }
  { const login = lang === 'ar' ? 'arabic.reporter' : 'admin';
    const page = await (await b.newContext({ viewport: { width: w, height: 900 } })).newPage();
    await page.goto(O + '/web/login'); await page.fill('input[name=login]', login); await page.fill('input[name=password]', login); await page.keyboard.press('Enter'); await page.waitForURL(/odoo/, { timeout: 30000 }); await page.waitForTimeout(1500);
    for (const [n, u] of Object.entries(odoo)) { await page.goto(O + u); await page.locator('.o_list_table tbody tr.o_data_row').first().waitFor({ timeout: 20000 }).catch(() => {}); await page.waitForTimeout(1500);
      console.log('odoo', lang, w, n, JSON.stringify(await page.evaluate(SWEEP))); }
    await page.goto(O + odoo.contacts); await page.locator('.o_list_table tbody tr.o_data_row').first().waitFor({ timeout: 20000 }); await page.locator('.o_list_table tbody tr.o_data_row td.o_data_cell').first().click(); await page.waitForTimeout(2500);
    console.log('odoo', lang, w, 'contact-open', JSON.stringify(await page.evaluate(SWEEP)));
    await page.context().close(); }
}
await b.close();
