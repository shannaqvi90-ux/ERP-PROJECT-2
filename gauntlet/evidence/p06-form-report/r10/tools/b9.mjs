import { open, text, focused, shot, BASE } from './lib.mjs';
const log = (...a) => console.log(...a);
const { browser, page, writes } = await open('admin@alnoor.example');
await page.goto(BASE + '/tenancy/companies'); await page.waitForTimeout(1500);
await page.keyboard.press('ArrowDown'); await page.keyboard.press('ArrowDown'); await page.keyboard.press('Enter'); await page.waitForTimeout(1500);
const ph = page.locator('form.record-form [name=phone]'); const orig = await ph.inputValue(); log('orig', orig);
for (const digits of ['9715055501', '97150555019']) {
  await ph.click(); await page.keyboard.press('Control+a'); await page.keyboard.press('Backspace');
  const n = writes.length;
  await page.keyboard.type(digits); await page.waitForTimeout(300);
  log(digits, 'shows', await ph.inputValue(), 'hint', await page.evaluate(() => document.querySelector('[name=phone]')?.closest('[data-field]')?.innerText.replace(/\n/g, ' / ')));
  await page.keyboard.press('Enter'); await page.waitForTimeout(1200);
  log(' after Enter new writes', writes.slice(n), 'field', await page.evaluate(() => document.querySelector('[name=phone]')?.closest('[data-field]')?.innerText.replace(/\n/g, ' / ')));
}
await ph.click(); await page.keyboard.press('Control+a'); await page.keyboard.press('Backspace'); await page.keyboard.type(orig.replace(/\D/g, '').replace(/^971/, '')); await page.keyboard.press('Enter'); await page.waitForTimeout(1200);
log('restored', await ph.inputValue());
await browser.close();
