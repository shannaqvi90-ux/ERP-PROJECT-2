import { browser, signIn, BASE } from './lib.mjs';
const S = '/home/shan/evidence-staging/p18-visual-design/r8/';
const O = 'http://localhost:8069';
const b = await browser();
{ const ctx = await b.newContext({ viewport: { width: 1366, height: 768 }, colorScheme: 'dark' }); const page = await ctx.newPage();
  await signIn(page, 'admin.ar@alnoor.example');
  await page.goto(BASE + '/numbering/sequences'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(2500);
  console.log('numbering ar 1366', await page.evaluate(() => { const g = document.querySelector('table[role=grid]').parentElement; return { scrollW: g.scrollWidth, clientW: g.clientWidth }; }));
  await page.screenshot({ path: S + '11-numbering-ar-1366.jpg', type: 'jpeg', quality: 65 });
  // empty state: search for nonsense
  await page.goto(BASE + '/contacts/contacts'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(1000);
  await page.locator('input[type=search], input.search').first().fill('zzqqxx-nothing'); await page.waitForTimeout(2500);
  console.log('empty ar', (await page.locator('main').innerText()).slice(-300).replace(/\n/g,' | '));
  await page.screenshot({ path: S + '13-empty-search-ar.jpg', type: 'jpeg', quality: 65 });
  await ctx.close(); }
{ const ctx = await b.newContext({ viewport: { width: 1366, height: 768 }, colorScheme: 'light' }); const page = await ctx.newPage();
  await signIn(page, 'admin@alnoor.example');
  await page.getByRole('button', { name: 'Light', exact: true }).first().click().catch(() => {}); await page.waitForTimeout(500);
  // loading skeleton: slow the list API
  await page.route('**/api/identity/users?**', async r => { await new Promise(x => setTimeout(x, 2500)); await r.continue().catch(() => {}); });
  await page.goto(BASE + '/identity/users'); await page.waitForTimeout(900);
  console.log('loading', await page.evaluate(() => ({ skel: document.querySelectorAll('[class*=skeleton], [aria-busy=true]').length, text: document.querySelector('main')?.innerText.slice(0, 200) })));
  await page.screenshot({ path: S + '14-loading-users-en-light.jpg', type: 'jpeg', quality: 60 });
  await page.unrouteAll({ behavior: "ignoreErrors" });
  await page.goto(BASE + '/identity/users'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(2500);
  await page.screenshot({ path: S + '12-users-en-light-1366.jpg', type: 'jpeg', quality: 65 });
  await page.getByRole('button', { name: 'Dark', exact: true }).first().click().catch(() => {});
  await ctx.close(); }
for (const [login, w, url, name] of [['admin', 1366, '/odoo/action-base.action_res_users', 'ref-users-en-1366'], ['arabic.reporter', 1440, '/odoo/action-base.action_partner_form?view_type=list', 'ref-contacts-ar-1440']]) {
  const ctx = await b.newContext({ viewport: { width: w, height: 768 } }); const page = await ctx.newPage();
  await page.goto(O + '/web/login'); await page.fill('input[name=login]', login); await page.fill('input[name=password]', login); await page.keyboard.press('Enter');
  await page.waitForURL(/odoo/, { timeout: 30000 }); await page.waitForTimeout(1500);
  await page.goto(O + url); await page.locator('.o_list_table tbody tr.o_data_row').first().waitFor({ timeout: 20000 }); await page.waitForTimeout(1500);
  await page.evaluate(() => { for (const el of document.querySelectorAll('.o_main_navbar .o_menu_brand, .o_navbar_apps_menu, img[src*=logo], .o_user_avatar')) el.style.visibility = 'hidden'; document.title = 'reference'; });
  await page.screenshot({ path: S + name + '.jpg', type: 'jpeg', quality: 65 });
  await ctx.close(); }
await b.close();
