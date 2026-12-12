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
const shot = async (page, name) => { await page.screenshot({ path: `${OUT}/${name}.jpg`, type: 'jpeg', quality: 60 }); note('shot', name); };
for (const [email, lang] of [['admin@alnoor.example', 'en'], ['admin.ar@alnoor.example', 'ar']]) {
  const { ctx, page } = await session(email, lang);
  await page.goto(BASE + '/integrations/webhooks'); await page.locator('main h1').waitFor(); await page.waitForTimeout(1000);
  await page.locator('main').focus(); await page.keyboard.press('Alt+n'); await page.waitForTimeout(800);
  const wf = page.locator('.list-record');
  await wf.locator('input[name="webhookName"]').focus(); await page.keyboard.type(`Critic kb ${lang} ${Date.now()%10000}`);
  await page.keyboard.press('Tab'); await page.keyboard.type('https://10.1.2.3/hook');
  // tab to the first event checkbox and tick it with Space
  for (let i = 0; i < 6; i++) { await page.keyboard.press('Tab'); const t = await page.evaluate(() => `${document.activeElement?.tagName}:${document.activeElement?.getAttribute('type')}:${document.activeElement?.getAttribute('name')}:${document.activeElement?.closest('label')?.textContent?.trim().slice(0,40)}`); if (t.startsWith('INPUT:checkbox') && !t.includes('isActive')) { note(lang, 'focused', t); await page.keyboard.press('Space'); break; } }
  await page.keyboard.press('Control+Enter'); await page.waitForTimeout(2000);
  note(lang, 'after save with private url:', (await wf.innerText()).slice(0, 500).replace(/\n/g, ' | '));
  await shot(page, `${lang}-webhook-private-url`);
  // now a public address
  await wf.locator('input[name="url"]').fill('https://example.com/critic-kb');
  await page.keyboard.press('Control+Enter'); await page.waitForTimeout(2000);
  note(lang, 'after save public:', (await page.locator('main').innerText()).slice(0, 400).replace(/\n/g, ' | '));
  await shot(page, `${lang}-webhook-created-secret`);
  await ctx.close();
}
// API reference ranking
{
  const { ctx, page } = await session('admin@alnoor.example', 'en');
  await page.goto(BASE + '/integrations/api'); await page.locator('main h1').waitFor(); await page.waitForTimeout(1500);
  for (const q of ['identity.users.update', 'PUT /api/identity/users', 'update user', 'change language']) {
    await page.locator('main').focus(); await page.keyboard.press('/'); await page.keyboard.press('Control+a'); await page.keyboard.type(q); await page.waitForTimeout(800);
    const ops = await page.locator('.ig-op').evaluateAll(els => els.slice(0, 4).map(e => e.textContent.trim().slice(0, 70)));
    note('api search', JSON.stringify(q), 'count', await page.locator('.ig-op').count(), 'first:', JSON.stringify(ops));
  }
  await ctx.close();
}
await browser.close();
fs.writeFileSync(`${OUT}/walk2.txt`, log.join('\n') + '\n');
