// Critic p16-contacts r5: keyboard walk-through of contacts in English and Arabic (Chromium).
import { chromium } from '/home/shan/critic/p16-contacts-r5/gauntlet/compare/node_modules/playwright-core/index.mjs';
const BASE = 'http://localhost:21670', OUT = '/home/shan/evidence-staging/p16-contacts/r5';
const lang = process.argv[2] || 'en';
const email = lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example';
const log = (...a) => console.log(`[${lang}]`, ...a);
const browser = await chromium.launch({ executablePath: '/home/shan/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome' });
const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
const errors = [];
page.on('response', r => { if (r.status() >= 500) errors.push(`${r.status()} ${r.url()}`); });
page.on('pageerror', e => errors.push('pageerror ' + e.message));
const shot = async (name) => page.screenshot({ path: `${OUT}/${name}.jpg`, type: 'jpeg', quality: 70 });
await page.goto(BASE + '/');
await page.locator('input[name="email"]:focus').waitFor();
await page.keyboard.type(email); await page.keyboard.press('Tab'); await page.keyboard.type('Demo-Pass-2026'); await page.keyboard.press('Enter');
await page.locator('nav[aria-label]').first().waitFor();
await page.waitForTimeout(800);
log('dir', await page.evaluate(() => document.documentElement.dir), 'lang', await page.evaluate(() => document.documentElement.lang));
// G then O: Contacts
await page.keyboard.press('g'); await page.keyboard.press('o');
await page.locator('table[role=grid] tbody tr').first().waitFor({ timeout: 20000 });
log('url', page.url(), 'h1', await page.locator('main h1').first().innerText());
// New contact by keyboard
await page.keyboard.press('Alt+n');
await page.waitForTimeout(1200);
const focused = await page.evaluate(() => document.activeElement?.closest('[data-field]')?.getAttribute('data-field') ?? document.activeElement?.tagName);
log('focused after Alt+N:', focused);
const name = focused === 'nameAr' ? `شركة الناقد ${Date.now() % 100000} للتجارة` : `Critic R5 ${lang} ${Date.now() % 100000} Trading LLC`;
await page.keyboard.type(name);
const codeHint = await page.locator('[data-field="code"]').first().innerText().catch(() => '(no code field)');
log('code field text:', codeHint.replace(/\s+/g, ' ').slice(0, 300));
// a duplicate e-mail to raise the warning
await page.locator('[data-field="email"] input').click();
await page.keyboard.type('info@coralpaints1.example');
await page.locator('[data-field="phone"] input').click();
await page.keyboard.type('97145550199');
await page.waitForTimeout(1500);
const aside = await page.locator('aside').first().innerText(); await page.locator('aside').first().evaluate(e => { const s = e.querySelector('[class*=scroll], form') ; (s||e).scrollTop = 0; });
log('duplicate warning shown:', /coral|المرجان/i.test(aside));
await shot(lang === 'ar' ? '06-new-contact-duplicate-ar' : '02-new-contact-duplicate-en');
await page.keyboard.press('Enter');
await page.waitForFunction(() => /\/contacts\/contacts\/[0-9a-f-]{36}/.test(location.pathname), null, { timeout: 15000 });
await page.waitForTimeout(1000);
const codeVal = await page.locator('[data-field="code"] input').first().inputValue().catch(() => null);
log('saved; reference field value:', codeVal, 'url', page.url());
await shot(lang === 'ar' ? '07-contact-saved-reference-ar' : '03-contact-saved-reference-en');
// Archive from the command palette (Ctrl+K), by keyboard
await page.keyboard.press('Control+k');
await page.waitForTimeout(500);
await page.keyboard.type(lang === 'ar' ? 'أرشفة' : 'Archive');
await page.waitForTimeout(800);
const pal = await page.locator('[role=dialog], [role=listbox]').first().innerText().catch(() => '');
log('palette shows:', pal.replace(/\s+/g, ' ').slice(0, 300));
await page.keyboard.press('Enter');
await page.waitForTimeout(1500);
const status = await page.locator('aside, main').first().innerText();
log('after archive command, archived marker present:', /Archived|مؤرشف/.test(status));
await shot(lang === 'ar' ? '08-contact-archived-ar' : '04-contact-archived-en');
// Document numbering screen: the contact sequence row
await page.keyboard.press('Escape');
await page.goto(BASE + '/numbering/sequences').catch(() => {});
await page.waitForTimeout(2500);
const body = await page.locator('main').first().innerText().catch(() => '');
const line = body.split('\n').filter(l => /Contact|جهة اتصال|CT-/.test(l)).slice(0, 6);
log('numbering screen lines:', JSON.stringify(line));
await shot(lang === 'ar' ? '09-numbering-contact-sequence-ar' : '05-numbering-contact-sequence-en');
// list in this language
await page.goto(BASE + '/contacts/contacts');
await page.locator('table[role=grid] tbody tr').first().waitFor({ timeout: 20000 });
await page.waitForTimeout(800);
const visibleEnglish = await page.evaluate(() => [...document.querySelectorAll('main th, main button, main h1, main label')].map(e => e.innerText.trim()).filter(t => /^[A-Za-z][A-Za-z ]{3,}$/.test(t)).slice(0, 20));
log('Latin-only labels on the list (ar should have few):', JSON.stringify(visibleEnglish));
await shot(lang === 'ar' ? '10-contacts-list-ar' : '01-contacts-list-en');
log('5xx / page errors:', JSON.stringify(errors));
await browser.close();
