import { open, text, focused, shot, BASE } from './lib.mjs';
const log = (...a) => console.log(...a);
{ // viewer read-only
  const { browser, page, writes } = await open('viewer@alnoor.example');
  await page.goto(BASE + '/tenancy/companies'); await page.waitForTimeout(1500);
  await page.keyboard.press('ArrowDown'); await page.keyboard.press('Enter'); await page.waitForTimeout(1500);
  const st = await page.evaluate(() => { const els = [...document.querySelectorAll('form.record-form input:not([type=file]), form.record-form select, form.record-form textarea')]; return { n: els.length, ro: els.filter(e => e.disabled || e.readOnly).length, save: [...document.querySelectorAll('button')].some(b => /^Save$/.test(b.innerText.trim())), reason: (document.querySelector('form.record-form')?.innerText.match(/(read-only|cannot|may not|permission)[^\n]*/i) || [''])[0] }; });
  log('viewer form', JSON.stringify(st));
  await page.locator('form.record-form [name=city]').click({ force: true }).catch(()=>{});
  await page.keyboard.type('X'); await page.keyboard.press('Enter'); await page.keyboard.press('Control+KeyS'); await page.keyboard.press('Alt+KeyZ'); await page.waitForTimeout(800);
  log('viewer writes', writes.filter(w => !w.includes('sign-in')));
  await shot(page, '05-en-viewer-readonly');
  await browser.close();
}
{ // Arabic admin form
  const { browser, page, writes } = await open('admin.ar@alnoor.example');
  await page.goto(BASE + '/contacts/contacts'); await page.waitForTimeout(2000);
  await page.keyboard.press('ArrowDown'); await page.keyboard.press('Enter'); await page.waitForTimeout(2000);
  log('ar dir', await page.evaluate(() => document.documentElement.dir), 'lang', await page.evaluate(() => document.documentElement.lang));
  log((await text(page, 'form.record-form')).slice(0, 1500).replace(/\n+/g, ' / '));
  log(await page.evaluate(() => [...document.querySelectorAll('form.record-form input, form.record-form select, form.record-form textarea, form.record-form [role=combobox]')].map(e => `${e.type||e.getAttribute('role')}:${e.name||e.getAttribute('aria-label')||''}`).join(' | ')));
  await shot(page, '06-ar-contact-form');
  // Save by keyboard in Arabic
  const jt = page.locator('form.record-form [name=jobTitle]');
  if (await jt.count()) { const o = await jt.inputValue(); await jt.click(); await page.keyboard.press('End'); await page.keyboard.type('1'); await page.keyboard.press('Control+KeyS'); await page.waitForTimeout(1200); log('ar save writes', writes.slice(-1), 'notice', (await text(page, 'main')).match(/حُفظ|تم الحفظ[^\n]*/)?.[0]); await jt.click(); await page.keyboard.press('Control+a'); await page.keyboard.type(o); await page.keyboard.press('Control+KeyS'); await page.waitForTimeout(1000); }
  await page.keyboard.press('Alt+KeyR'); await page.waitForTimeout(800);
  log('ar Alt+R menu', (await text(page, '[role=menu]')).replace(/\n/g, ' / '), 'focus', await focused(page));
  await page.keyboard.press('Escape');
  await browser.close();
}
