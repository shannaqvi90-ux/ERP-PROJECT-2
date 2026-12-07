// W3 (AR, keyboard): find one user among 100,000 by keyboard, change language and default company, add a role in one company,
// deactivate and reactivate, reset password; then 5 wrong passwords lock the user, the history shows it, and the admin unblocks.
import { browser, fresh, signIn, shot, log, saveLog, focused, BASE } from './lib.mjs';
const b = await browser();
const { page } = await fresh(b, 'ar');
await signIn(page, 'admin.ar@alnoor.example');
await page.locator('header').first().waitFor(); await page.waitForTimeout(1200);
await page.keyboard.press('Escape');
await page.keyboard.press('g'); await page.keyboard.press('u');
await page.locator('table tbody tr').first().waitFor();
log('focus:', await focused(page));
log('count text:', ((await page.locator('main').innerText()).match(/[\d,٠-٩٬]+\s+مستخدم/) || [''])[0]);
const t0 = Date.now();
await page.keyboard.type('Majid Anil Pillai');
await page.waitForFunction(() => document.querySelectorAll('table tbody tr').length === 1, null, { timeout: 10000 }).catch(() => {});
log(`rows after typing full name: ${await page.locator('table tbody tr').count()} in ${Date.now() - t0} ms; row:`, (await page.locator('table tbody tr').first().innerText()).replace(/\s+/g, ' '));
await page.keyboard.press('Enter');
await page.locator('aside h2').waitFor();
log('opened:', await page.locator('aside h2').innerText(), 'focus:', await focused(page));
await shot(page, '07-user-found-among-100000-details-ar.jpg');
const details = await page.locator('aside').innerText();
log('details text:', details.replace(/\s+/g, ' ').slice(0, 900));
// labels of controls
const labels = await page.locator('aside label').allInnerTexts();
log('labels:', labels.join(' | '));
const selects = await page.locator('aside select').evaluateAll((els) => els.map((e) => `${e.name}:${e.value}:${[...e.options].map((o) => o.text).join('/')}`));
log('selects:', selects.join(' || '));
saveLog('w3-user-ar.txt');
await b.close();
