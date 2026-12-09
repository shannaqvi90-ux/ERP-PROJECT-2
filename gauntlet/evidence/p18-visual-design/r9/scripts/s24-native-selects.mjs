// Visible native <select> elements (browser-drawn drop-downs) on main screens, EN and AR.
import { browser, signIn, BASE } from './lib.mjs';
const SHOT = '/home/shan/evidence-staging/p18-visual-design/r9/';
const b = await browser();
const vis = () => [...document.querySelectorAll('select')].filter(s => s.offsetParent && s.getAttribute('aria-hidden') !== 'true' && !s.classList.contains('search-select-native')).map(s => (s.name || s.getAttribute('aria-label') || s.closest('label')?.innerText.split('\n')[0] || '?') + '[' + s.options.length + ' options]');
for (const lang of ['en', 'ar']) {
  const ctx = await b.newContext({ viewport: { width: 1440, height: 900 }, colorScheme: 'dark' });
  const page = await ctx.newPage();
  await signIn(page, lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
  const visit = async (name, path, then) => {
    await page.goto(BASE + path); await page.waitForTimeout(2500);
    if (then) await then();
    console.log(lang, name, JSON.stringify(await page.evaluate(vis)));
  };
  await visit('user form', '/identity/users?q=viewer%40alnoor.example', async () => { await page.locator('tbody tr.list-row').first().click(); await page.waitForTimeout(2000); });
  await visit('contact form', '/contacts/contacts?q=C073519', async () => { await page.locator('tbody tr.list-row').first().click(); await page.waitForTimeout(2000); });
  await visit('new contact', '/contacts/contacts', async () => { await page.keyboard.press('Alt+n').catch(() => {}); await page.waitForTimeout(1500); });
  await visit('company form', '/tenancy/companies', async () => { await page.locator('tbody tr.list-row').first().click(); await page.waitForTimeout(2000); });
  await visit('list filter (contacts, column menu > Filter)', '/contacts/contacts', async () => {
    await page.locator('th[data-column="email"] button').last().click(); await page.waitForTimeout(500);
    await page.getByRole('menuitem').filter({ hasText: lang === 'ar' ? 'تصفية' : 'Filter' }).first().click(); await page.waitForTimeout(800);
    if (lang === 'en') await page.screenshot({ path: SHOT + '06-list-filter-native-select-en-dark.jpg', type: 'jpeg', quality: 70 });
  });
  await ctx.close();
}
await b.close();
