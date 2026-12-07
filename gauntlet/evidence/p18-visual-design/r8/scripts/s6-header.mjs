import { browser, signIn, BASE } from './lib.mjs';
const b = await browser();
for (const lang of ['en', 'ar']) for (const w of [1366, 1440, 1920]) {
  const page = await (await b.newContext({ viewport: { width: w, height: 900 } })).newPage();
  await signIn(page, lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example');
  await page.goto(BASE + '/contacts/contacts'); await page.locator('tbody tr.list-row').first().waitFor(); await page.waitForTimeout(1500);
  const r = await page.evaluate(() => {
    const out = [];
    for (const el of document.querySelectorAll('header *, .topbar *, [role=banner] *, .statusbar *, footer *')) {
      if (el.children.length > 0 && el.tagName !== 'BUTTON') continue;
      const cs = getComputedStyle(el); if (el.getBoundingClientRect().width === 0) continue;
      if (el.scrollWidth > el.clientWidth + 1 && (cs.overflow !== 'visible' || cs.textOverflow === 'ellipsis')) out.push({ tag: el.tagName, cls: el.className?.toString().slice(0, 40), text: el.textContent.trim().slice(0, 50), need: el.scrollWidth, has: el.clientWidth, title: !!(el.title || el.closest('[title]')) });
    }
    return out;
  });
  console.log(lang, w, JSON.stringify(r));
}
await b.close();
