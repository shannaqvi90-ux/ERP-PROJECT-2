import path from 'node:path';
const [harness, html, out] = process.argv.slice(2);
const { launch, newContext } = await import(path.join(harness, 'lib', 'browser.mjs'));
const b = await launch(); const p = await (await newContext(b)).newPage();
await p.setViewportSize({ width: 1400, height: 900 });
await p.goto('file://' + html); await p.screenshot({ path: out, type: 'jpeg', quality: 60 });
console.log(await p.$$eval('h2', hs => hs.map(h => h.textContent).join(', ')));
await b.close();
