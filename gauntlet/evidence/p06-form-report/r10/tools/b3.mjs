import { open, text, focused, shot, BASE } from './lib.mjs';
const { browser, page, writes } = await open('admin@alnoor.example');
const log = (...a) => console.log(...a);
await page.goto(BASE + '/tenancy/companies'); await page.waitForTimeout(1500);
await page.keyboard.press('ArrowDown'); await page.keyboard.press('Enter'); await page.waitForTimeout(1500);
const url1 = page.url();
const city = page.locator('[name=city]');
const orig = await city.inputValue(); log('city', orig);
// dirty then discard by Alt+Z
await city.click(); await page.keyboard.press('End'); await page.keyboard.type(' X');
log('dirty marker?', await page.evaluate(() => document.querySelector('[data-dirty], .dirty, [aria-label*="unsaved" i]')?.outerHTML?.slice(0,200) ?? (document.body.innerText.match(/unsaved[^\n]*/i)||[''])[0]));
await page.keyboard.press('Alt+KeyZ'); await page.waitForTimeout(500);
log('after Alt+Z city', await city.inputValue(), 'writes', writes.length);
// dirty then Alt+PageDown
await city.click(); await page.keyboard.press('End'); await page.keyboard.type(' Y');
await page.keyboard.press('Alt+PageDown'); await page.waitForTimeout(800);
log('Alt+PageDown while dirty -> url same?', page.url() === url1, 'dialog:', (await text(page, '[role=dialog], [role=alertdialog], dialog')).slice(0, 300).replace(/\n/g, ' / '));
await shot(page, '02-en-leave-warning');
await page.keyboard.press('Escape'); await page.waitForTimeout(400);
log('after Escape focus', await focused(page), 'url same', page.url() === url1, 'city', await city.inputValue().catch(()=>'?'));
// leave by menu link while dirty
// Save by Ctrl+S
await city.click(); await page.keyboard.press('Control+a'); await page.keyboard.type(orig + ' Z');
await page.keyboard.press('Control+KeyS'); await page.waitForTimeout(1200);
log('after Ctrl+S writes', writes.slice(-2), 'notice', (await text(page, 'main')).match(/Saved[^\n]*/)?.[0]);
// restore with Ctrl+Enter
await city.click(); await page.keyboard.press('Control+a'); await page.keyboard.type(orig);
await page.keyboard.press('Control+Enter'); await page.waitForTimeout(1200);
log('after Ctrl+Enter writes', writes.length, 'city', await city.inputValue());
// server validation
const trn = page.locator('[name=taxRegistrationNumber]'); const trnOrig = await trn.inputValue();
await trn.click(); await page.keyboard.press('Control+a'); await page.keyboard.type('12345');
await page.keyboard.press('Enter'); await page.waitForTimeout(1200);
log('validation focus', await focused(page), 'msg', await page.evaluate(() => document.querySelector('[name=taxRegistrationNumber]')?.closest('[data-field]')?.innerText?.slice(0, 200)));
log('main message', (await text(page, 'main')).match(/(could not|error|fix)[^\n]*/i)?.[0]);
await shot(page, '03-en-server-validation');
await page.keyboard.press('Alt+KeyZ'); await page.waitForTimeout(400);
log('trn after discard', await trn.inputValue(), trnOrig);
// beforeunload when dirty
await city.click(); await page.keyboard.type('Q');
let dialogType = null; page.once('dialog', async d => { dialogType = d.type(); await d.dismiss(); });
await page.reload().catch(e => log('reload', e.message.slice(0, 80))); await page.waitForTimeout(800);
log('reload while dirty dialog:', dialogType);
await page.keyboard.press('Alt+KeyZ').catch(()=>{});
// next/previous clean
await page.goto(url1); await page.waitForTimeout(1500);
await page.locator('[name=city]').click();
await page.keyboard.press('Alt+PageDown'); await page.waitForTimeout(1200);
log('next url', page.url(), (await text(page, 'main h1, main h2')).slice(0, 80));
await page.keyboard.press('Alt+PageUp'); await page.waitForTimeout(1200);
log('prev back', page.url() === url1);
// print Alt+R
await page.locator('[name=city]').click();
await page.keyboard.press('Alt+KeyR'); await page.waitForTimeout(800);
log('Alt+R focus', await focused(page), 'menu', (await text(page, '[role=menu]')).replace(/\n/g, ' / '));
await shot(page, '04-en-print-menu');
log('writes total', writes);
await browser.close();
