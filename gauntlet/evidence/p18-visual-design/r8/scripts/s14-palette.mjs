import { browser, signIn, BASE } from './lib.mjs';
const SHOT = '/home/shan/evidence-staging/p18-visual-design/r8/';
const b = await browser();
for (const lang of ['en','ar']) {
const ctx = await b.newContext({ viewport: { width: 1440, height: 900 } }); const page = await ctx.newPage();
await signIn(page, lang==='ar'?'admin.ar@alnoor.example':'admin@alnoor.example');
await page.keyboard.press('Control+k'); await page.waitForTimeout(400);
await page.keyboard.type('C035225'); await page.waitForTimeout(1800);
const opts = await page.evaluate(() => [...document.querySelectorAll('[role=option]')].map(o => (o.getAttribute('aria-selected') === 'true' ? '*' : '') + o.textContent.trim().slice(0, 80)));
console.log(lang, 'options', JSON.stringify(opts.slice(0, 10)));
await page.keyboard.press('Tab'); await page.waitForTimeout(900);
const after = await page.evaluate(() => [...document.querySelectorAll('[role=option], [role=menuitem]')].map(o => o.textContent.trim().slice(0, 80)));
console.log(lang, 'after Tab', JSON.stringify(after.slice(0, 20)));
await page.screenshot({ path: SHOT + `06-palette-record-actions-${lang}.jpg`, type: 'jpeg', quality: 70 });
await page.keyboard.press('Escape'); await page.keyboard.press('Escape');
// '>' commands and '#' documents
await page.keyboard.press('Control+k'); await page.waitForTimeout(400);
await page.keyboard.type('>'); await page.waitForTimeout(1200);
console.log(lang, '> cmds', JSON.stringify((await page.evaluate(() => [...document.querySelectorAll('[role=option]')].map(o => o.textContent.trim().slice(0, 50)))).slice(0,12)));
await page.keyboard.press('Control+a'); await page.keyboard.type('#'); await page.waitForTimeout(1200);
console.log(lang, '# docs', JSON.stringify((await page.evaluate(() => [...document.querySelectorAll('[role=option]')].map(o => o.textContent.trim().slice(0, 50)))).slice(0,12)));
await ctx.close();
}
await b.close();
