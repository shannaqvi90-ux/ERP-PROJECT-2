import { browser, BASE } from './lib.mjs';
const SHOT = '/home/shan/evidence-staging/p18-visual-design/r8/';
const b = await browser();
for (const lang of ['ar', 'en']) {
  const page = await (await b.newContext({ viewport: { width: 1440, height: 900 } })).newPage();
  const errs = []; page.on('pageerror', e => errs.push(String(e))); page.on('response', r => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const log = (...a) => console.log(lang, ...a);
  await page.goto(BASE + '/'); await page.locator('input[name=email]').waitFor();
  await page.keyboard.type(lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example'); await page.keyboard.press('Tab');
  await page.keyboard.type('Demo-Pass-2026'); await page.keyboard.press('Enter');
  await page.locator('nav').first().waitFor(); await page.waitForTimeout(1200);
  log('dir', await page.evaluate(() => document.documentElement.dir), 'lang', await page.evaluate(() => document.documentElement.lang));
  await page.keyboard.press('g'); await page.keyboard.press('o'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(800);
  log('after G O', page.url());
  await page.keyboard.press('/'); await page.keyboard.type('C096225'); await page.waitForTimeout(1500);
  await page.keyboard.press('Enter'); await page.waitForTimeout(1500);
  log('after search Enter', page.url(), 'focus', await page.evaluate(() => document.activeElement?.tagName + ' ' + (document.activeElement?.getAttribute('aria-label') || document.activeElement?.name || '')));
  await page.keyboard.press('ArrowDown'); await page.keyboard.press('Enter'); await page.waitForTimeout(1500);
  log('after row Enter', page.url());
  const form = await page.evaluate(() => [...document.querySelectorAll('form label, .record-form label')].slice(0, 6).map(l => l.textContent.trim()));
  log('form labels', JSON.stringify(form));
  // go to exchange rates and add a rate by keyboard to see date and money fields
  await page.keyboard.press('Escape'); await page.waitForTimeout(400); await page.locator('body').click({ position: { x: 700, y: 870 } }).catch(() => {});
  await page.keyboard.press('g'); await page.keyboard.press('x'); await page.locator('tbody tr.list-row').first().waitFor({ timeout: 10000 }).catch(() => {}); await page.waitForTimeout(1000);
  log('rates url', page.url(), 'first row', (await page.locator('tbody tr.list-row').first().innerText().catch(() => '')).replace(/\s+/g, ' ').slice(0, 160));
  await page.keyboard.press('Alt+n'); await page.waitForTimeout(1500);
  const fields = await page.evaluate(() => [...document.querySelectorAll('input, [role=combobox], select')].filter(e => e.getBoundingClientRect().width > 0).map(e => `${e.tagName}${e.getAttribute('role') ? '[' + e.getAttribute('role') + ']' : ''}:${e.getAttribute('aria-label') || e.name || ''}=${e.value || e.textContent?.trim().slice(0, 20) || ''}`).slice(0, 12));
  log('new rate fields', JSON.stringify(fields));
  await page.screenshot({ path: SHOT + `08-new-rate-${lang}.jpg`, type: 'jpeg', quality: 65 });
  log('errors', JSON.stringify(errs));
  await page.context().close();
}
await b.close();
