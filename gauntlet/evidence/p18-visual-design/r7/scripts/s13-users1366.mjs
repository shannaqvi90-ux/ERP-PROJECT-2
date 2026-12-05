import { browser, signIn, measureGrid, BASE } from './lib.mjs';
const b = await browser(); const page = await (await b.newContext({ viewport: { width: 1366, height: 768 } })).newPage();
await signIn(page, 'admin.ar@alnoor.example');
await page.goto(BASE + '/numbering/sequences'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(3000);
const m = await measureGrid(page); console.log(JSON.stringify({ scroll: m.scroll, outside: m.outside, widths: m.widths.join(' ') }));
console.log(await page.evaluate(() => { const g = document.querySelector('table[role=grid]').parentElement; return { scrollW: g.scrollWidth, clientW: g.clientWidth }; }));
await page.screenshot({ path: '/home/shan/evidence-staging/p18-visual-design/r7/04-numbering-ar-1366-sideways.jpg', type: 'jpeg', quality: 65 });
await b.close();
