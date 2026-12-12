import { chromium } from 'playwright';
import fs from 'fs';
const BASE = 'http://localhost:21550';
const OUT = '/home/shan/evidence-staging/p15-api-docs/r4/browser';
const log = []; const note = (...a) => { const s = a.join(' '); log.push(s); console.log(s); };
const browser = await chromium.launch();
async function session(email, lang) {
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
  const page = await ctx.newPage();
  page.on('response', r => { if (r.status() >= 500) note('SERVER ERROR', r.status(), r.url()); });
  page.on('pageerror', e => note('PAGE ERROR', e.message));
  await page.goto(BASE + '/');
  await page.evaluate(l => { localStorage.clear(); localStorage.setItem('erp.language', l); }, lang);
  await page.goto(BASE + '/');
  await page.locator('input[name="email"]').waitFor();
  await page.keyboard.type(email); await page.keyboard.press('Tab'); await page.keyboard.type('Demo-Pass-2026'); await page.keyboard.press('Enter');
  await page.locator('main h1').waitFor({ timeout: 30000 });
  return { ctx, page };
}
async function palette(page, text) {
  await page.keyboard.press('Control+k');
  await page.keyboard.type(text);
  await page.waitForTimeout(600);
  await page.keyboard.press('Enter');
  await page.waitForTimeout(1500);
}
const shot = async (page, name) => { await page.screenshot({ path: `${OUT}/${name}.jpg`, type: 'jpeg', quality: 60 }); note('shot', name); };

for (const [email, lang, words] of [['admin@alnoor.example', 'en', { tokens: 'API tokens', hooks: 'Webhooks', del: 'Deliveries', api: 'API reference' }], ['admin.ar@alnoor.example', 'ar', null]]) {
  const { ctx, page } = await session(email, lang);
  note('---', lang, 'dir=', await page.evaluate(() => document.documentElement.dir), 'url', page.url());
  // tokens via the go chord
  await page.locator('main').focus();
  await page.keyboard.press('g'); await page.keyboard.press('t');
  await page.waitForTimeout(1500);
  note(lang, 'g t ->', page.url(), 'h1', await page.locator('main h1').textContent());
  await page.keyboard.press('Alt+n'); await page.waitForTimeout(800);
  const form = page.locator('.list-record');
  await form.locator('input[name="tokenName"]').fill(`Critic ${lang} ${Date.now() % 100000}`);
  // tick the first permission checkbox by keyboard
  const cb = form.getByRole('checkbox').first(); await cb.focus(); await page.keyboard.press('Space');
  await shot(page, `${lang}-token-new`);
  await page.keyboard.press('Control+Enter'); await page.waitForTimeout(1500);
  const secret = await page.getByTestId('token-secret').textContent().catch(() => null);
  note(lang, 'token secret shown:', !!secret, secret ? secret.length : '');
  await shot(page, `${lang}-token-secret`);
  await page.keyboard.press('Escape'); await page.waitForTimeout(500);
  // webhooks
  await page.goto(BASE + '/integrations/webhooks'); await page.locator('main h1').waitFor(); await page.waitForTimeout(1000);
  note(lang, 'webhooks h1', await page.locator('main h1').textContent());
  await page.locator('main').focus(); await page.keyboard.press('Alt+n'); await page.waitForTimeout(800);
  const wf = page.locator('.list-record');
  const inputs = await wf.locator('input, select, textarea').evaluateAll(els => els.map(e => `${e.tagName}:${e.getAttribute('name')}:${e.type}`));
  note(lang, 'webhook form fields', inputs.join(' '));
  await wf.locator('input[name="webhookName"]').fill(`Critic hook ${lang}`).catch(e => note('no webhookName', e.message));
  await wf.locator('input[name="url"]').fill('https://127.0.0.1/x').catch(e => note('no url', e.message));
  await page.keyboard.press('Control+Enter'); await page.waitForTimeout(1500);
  await shot(page, `${lang}-webhook-refused-private`);
  const errs = await wf.locator('[role=alert], .field-error, .error').allTextContents().catch(() => []);
  note(lang, 'webhook errors shown', JSON.stringify(errs).slice(0, 400));
  await page.keyboard.press('Escape'); await page.waitForTimeout(500);
  // deliveries
  await page.goto(BASE + '/integrations/deliveries'); await page.locator('main h1').waitFor(); await page.waitForTimeout(1500);
  await page.locator('table[role=grid] tbody tr').first().click(); await page.waitForTimeout(1500);
  await shot(page, `${lang}-delivery-detail`);
  const det = await page.locator('.list-record').innerText().catch(() => '');
  note(lang, 'delivery detail text', det.slice(0, 600).replace(/\n/g, ' | '));
  // api reference
  await page.goto(BASE + '/integrations/api'); await page.locator('main h1').waitFor(); await page.waitForTimeout(1500);
  await page.locator('main').focus(); await page.keyboard.press('/'); await page.keyboard.type('identity.users.update'); await page.waitForTimeout(800);
  await page.keyboard.press('ArrowDown'); await page.waitForTimeout(800);
  await shot(page, `${lang}-api-reference`);
  const detail = await page.locator('.ig-api-detail').innerText().catch(() => '');
  note(lang, 'api detail', detail.slice(0, 900).replace(/\n/g, ' | '));
  await ctx.close();
}
await browser.close();
fs.writeFileSync(`${OUT}/walk.txt`, log.join('\n') + '\n');
