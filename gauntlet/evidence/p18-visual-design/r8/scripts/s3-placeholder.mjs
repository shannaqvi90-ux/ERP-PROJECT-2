import { browser, signIn, BASE } from './lib.mjs';
const b = await browser();
for (const [lang, w] of [['ar', 1440], ['ar', 1366], ['ar', 1920], ['en', 1366]]) {
  const page = await (await b.newContext({ viewport: { width: w, height: 900 } })).newPage();
  await signIn(page, lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
  await page.goto(BASE + '/contacts/contacts'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(2000);
  const r = await page.evaluate(() => [...document.querySelectorAll('main input')].filter(i => i.placeholder).map(i => {
    const c = document.createElement('canvas').getContext('2d'); const cs = getComputedStyle(i); c.font = `${cs.fontWeight} ${cs.fontSize} ${cs.fontFamily}`;
    const need = c.measureText(i.placeholder).width; const pad = parseFloat(cs.paddingLeft) + parseFloat(cs.paddingRight);
    return { ph: i.placeholder.slice(0, 40), need: Math.round(need), box: Math.round(i.clientWidth - pad), title: !!i.title };
  }));
  console.log(lang, w, JSON.stringify(r));
}
await b.close();
