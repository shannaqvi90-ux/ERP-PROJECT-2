import { browser, signIn, BASE } from './lib.mjs';
const SHOT = '/home/shan/evidence-staging/p18-visual-design/r7/';
const b = await browser();
const page = await (await b.newContext({ viewport: { width: 1440, height: 900 } })).newPage();
await signIn(page, 'admin.ar@alnoor.example');
await page.goto(BASE + '/currency/rates'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(800);
const th = page.locator('th[data-column]').first();
const btns = th.locator('button');
console.log('header buttons', await btns.count(), await th.getAttribute('data-column'));
await btns.last().click(); await page.waitForTimeout(800); console.log('menu', (await page.locator('[role=menu], [role=dialog], .menu').first().innerText().catch(()=>'none')).slice(0,300)); const between = page.getByText('تصفية…').first(); if (await between.count()) { await between.click().catch(()=>{}); await page.waitForTimeout(600); }
await page.locator('.date-input input').first().fill('01/09/2026').catch(()=>{}); await page.locator('.date-input input').nth(1).fill('30/09/2026').catch(()=>{}); await page.waitForTimeout(300);
const r = await page.evaluate(() => [...document.querySelectorAll('.date-input')].filter(d => d.getBoundingClientRect().width > 0).map(d => { const i = d.querySelector('input'); const bt = d.querySelector('.date-picker-button'); const a = i.getBoundingClientRect(), q = bt.getBoundingClientRect(); const cs = getComputedStyle(i); return { value: i.value, inputL: Math.round(a.left), textStartsAt: Math.round(a.left + parseFloat(cs.paddingLeft)), buttonL: Math.round(q.left), buttonR: Math.round(q.right) }; }));
console.log(JSON.stringify(r));
const box = await page.locator('.date-input').first().boundingBox().catch(() => null);
if (box) await page.screenshot({ path: SHOT + '10-date-range-filter-ar.jpg', type: 'jpeg', quality: 70, clip: { x: Math.max(0, box.x - 40), y: Math.max(0, box.y - 120), width: 420, height: 260 } });
await b.close();
