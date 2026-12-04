import fs from 'fs';
import { browser, signIn, BASE } from './lib.mjs';
const C = fs.readFileSync(new URL('./contrast.js', import.meta.url), 'utf8');
const b = await browser();
for (const lang of ['en', 'ar']) {
  const page = await (await b.newContext({ viewport: { width: 1440, height: 900 } })).newPage();
  await signIn(page, lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
  for (const th of ['light', 'dark', 'hc']) {
    await page.evaluate(t => { document.documentElement.dataset.theme = t; }, th);
    for (const u of ['/', '/contacts/contacts', '/numbering/sequences']) {
      await page.goto(BASE + u); await page.waitForTimeout(2500);
      await page.evaluate(t => { document.documentElement.dataset.theme = t; }, th); await page.waitForTimeout(300);
      console.log(lang, th, u, JSON.stringify(await page.evaluate(C)));
    }
  }
  await page.context().close();
}
await b.close();
