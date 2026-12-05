import { browser, signIn, measureGrid, BASE } from './lib.mjs';
const SHOT = '/home/shan/evidence-staging/p18-visual-design/r7/';
const b = await browser();
const res = {};
async function ctxFor(lang, width = 1440, scheme = 'dark') {
  const ctx = await b.newContext({ viewport: { width, height: 900 }, colorScheme: scheme });
  const page = await ctx.newPage();
  page.errs = []; page.on('pageerror', e => page.errs.push(String(e))); page.on('response', r => { if (r.status() >= 500) page.errs.push(r.status() + ' ' + r.url()); });
  await signIn(page, lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
  return { ctx, page };
}
for (const lang of ['en', 'ar']) {
  const { ctx, page } = await ctxFor(lang);
  // home
  await page.goto(BASE + '/'); await page.waitForTimeout(3000);
  res[lang + ' home'] = (await page.locator('main').innerText()).slice(0, 600);
  if (lang === 'ar') await page.screenshot({ path: SHOT + '05-home-ar-dark.jpg', type: 'jpeg', quality: 70 });
  // contacts with a contact open
  await page.goto(BASE + '/contacts/contacts'); await page.locator('tbody tr.list-row').first().waitFor();
  await page.waitForTimeout(2500);
  res[lang + ' contacts cols'] = (await measureGrid(page)).widths.join(' ');
  res[lang + ' contacts placeholder'] = await page.evaluate(() => { const i = document.querySelector('input[type=search], input[placeholder]'); return i ? { ph: i.placeholder, sw: i.scrollWidth, cw: i.clientWidth, title: i.title } : null; });
  res[lang + ' tabs'] = await page.evaluate(() => [...document.querySelectorAll('[role=tab]')].map(t => t.textContent.trim()));
  await page.locator('tbody tr.list-row').nth(2).click(); await page.waitForTimeout(3000);
  const m = await measureGrid(page);
  res[lang + ' contacts open'] = { cut: m.cutCount, untitled: m.untitled, scroll: m.scroll, sample: m.cut.slice(0, 6), widths: m.widths.join(' ') };
  await page.screenshot({ path: SHOT + `01-contacts-open-${lang}-dark-1440.jpg`, type: 'jpeg', quality: 70 });
  // native selects anywhere on contact form
  res[lang + ' native selects on page'] = await page.evaluate(() => document.querySelectorAll('select').length);
  // palette tab on a record
  await page.keyboard.press('Control+k'); await page.waitForTimeout(500);
  await page.keyboard.type('Al'); await page.waitForTimeout(1500);
  await page.keyboard.press('Tab'); await page.waitForTimeout(800);
  res[lang + ' palette tab'] = (await page.locator('[role=dialog]').first().innerText().catch(() => '')).slice(0, 500);
  if (lang === 'en') await page.screenshot({ path: SHOT + '06-palette-record-actions-en.jpg', type: 'jpeg', quality: 70 });
  await page.keyboard.press('Escape');
  res[lang + ' errors'] = page.errs;
  await ctx.close();
}
await b.close();
for (const [k, v] of Object.entries(res)) console.log('##', k, typeof v === 'string' ? v : JSON.stringify(v));
