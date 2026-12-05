import { browser, signIn, BASE } from './lib.mjs';
const SHOT = '/home/shan/evidence-staging/p18-visual-design/r7/';
const b = await browser();
for (const lang of ['ar', 'en']) {
  const page = await (await b.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 2 })).newPage();
  await signIn(page, lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
  await page.goto(BASE + '/currency/rates'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(800);
  await page.keyboard.press('Alt+n'); await page.waitForTimeout(1500);
  const info = await page.evaluate(() => {
    const lab = [...document.querySelectorAll('label')].find(l => /التاريخ|^Date$/.test(l.textContent.trim()));
    const inp = lab ? (lab.htmlFor ? document.getElementById(lab.htmlFor) : lab.parentElement.querySelector('input')) : null;
    if (!inp) return 'no date input';
    const r = inp.getBoundingClientRect(); const wrap = inp.parentElement;
    const icons = [...wrap.querySelectorAll('svg, button, [class*=icon]')].map(i => { const q = i.getBoundingClientRect(); return { tag: i.tagName, cls: i.className?.baseVal ?? i.className, x0: Math.round(q.left), x1: Math.round(q.right) }; });
    const cs = getComputedStyle(inp);
    return { type: inp.type, value: inp.value, dir: cs.direction, textAlign: cs.textAlign, padL: cs.paddingLeft, padR: cs.paddingRight, x0: Math.round(r.left), x1: Math.round(r.right), y: Math.round(r.top), icons };
  });
  console.log(lang, JSON.stringify(info));
  if (typeof info === 'object') await page.screenshot({ path: SHOT + `09-date-field-${lang}.jpg`, type: 'jpeg', quality: 75, clip: { x: info.x0 - 10, y: info.y - 40, width: info.x1 - info.x0 + 20, height: 90 } });
  // open the picker by keyboard
  await page.context().close();
}
await b.close();
