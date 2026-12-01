// Critic p01 r17: mean brightness (0-255) of every blind shot in a compare folder, grouped by product via key.json.
// Usage: node blind-brightness.mjs <harness dir> <compare out dir>
import fs from 'node:fs'; import path from 'node:path';
const [harness, out] = process.argv.slice(2);
const { launch, newContext } = await import(path.join(harness, 'lib', 'browser.mjs'));
const key = JSON.parse(fs.readFileSync(path.join(out, 'key.json'), 'utf8'));
const browser = await launch();
const page = await (await newContext(browser)).newPage();
const rows = [];
for (const [file, info] of Object.entries(key.shots)) {
  const p = path.join(out, 'blind', 'shots', file);
  if (!fs.existsSync(p)) continue;
  const b64 = fs.readFileSync(p).toString('base64');
  const mime = file.endsWith('.png') ? 'image/png' : 'image/jpeg';
  await page.setContent(`<img id="i" src="data:${mime};base64,${b64}">`);
  const mean = await page.evaluate(async () => { const img = document.getElementById('i'); await img.decode();
    const c = document.createElement('canvas'); c.width = img.naturalWidth; c.height = img.naturalHeight; const g = c.getContext('2d'); g.drawImage(img, 0, 0);
    const d = g.getImageData(0, 0, c.width, c.height).data; let s = 0; for (let i = 0; i < d.length; i += 4) s += (d[i] + d[i+1] + d[i+2]) / 3; return s / (d.length / 4); });
  const product = typeof info === 'string' ? info : (info.product || JSON.stringify(info));
  rows.push({ file, product, task: info.task, moment: info.moment, mean: Math.round(mean) });
}
await browser.close();
rows.sort((a, b) => String(a.product).localeCompare(String(b.product)) || a.mean - b.mean);
for (const r of rows) console.log(`${r.product}\t${r.mean}\t${r.task ?? ''}\t${r.moment ?? ''}\t${r.file}`);
for (const prod of [...new Set(rows.map(r => r.product))]) { const m = rows.filter(r => r.product === prod).map(r => r.mean); console.log(`# ${prod}: n=${m.length} min=${Math.min(...m)} max=${Math.max(...m)}`); }
