// render page N of a PDF with pdf.js inside Chromium and screenshot it; print text of first page
import fs from 'node:fs';
import { chromium } from '/home/shan/critic/p06-form-report-r10/gauntlet/compare/node_modules/playwright-core/index.mjs';
const PJ = '/tmp/claude-1000/-home-shan-ERP-PROJECT-2/05653939-cfaa-424f-8082-bbd46d0114d5/scratchpad/pdfjs/node_modules/pdfjs-dist/build/';
const [file, out, pageNo = '1'] = process.argv.slice(2);
const browser = await chromium.launch({ executablePath: '/home/shan/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome' });
const page = await browser.newPage({ viewport: { width: 1000, height: 1300 } });
await page.route('http://pdf.local/**', async r => {
  const u = new URL(r.request().url()).pathname.slice(1);
  if (u === 'doc.pdf') return r.fulfill({ body: fs.readFileSync(file), contentType: 'application/pdf' });
  if (u === 'index.html') return r.fulfill({ body: '<html><body style="margin:0;background:#888"><canvas id=c></canvas></body></html>', contentType: 'text/html' });
  return r.fulfill({ body: fs.readFileSync(PJ + u), contentType: 'text/javascript' });
});
await page.goto('http://pdf.local/index.html');
const info = await page.evaluate(async (n) => {
  const pdfjs = await import('http://pdf.local/pdf.mjs');
  pdfjs.GlobalWorkerOptions.workerSrc = 'http://pdf.local/pdf.worker.mjs';
  const doc = await pdfjs.getDocument('http://pdf.local/doc.pdf').promise;
  const p = await doc.getPage(n);
  const vp = p.getViewport({ scale: 1.6 });
  const c = document.getElementById('c'); c.width = vp.width; c.height = vp.height;
  await p.render({ canvasContext: c.getContext('2d'), viewport: vp }).promise;
  const tc = await p.getTextContent();
  return { pages: doc.numPages, text: tc.items.map(i => i.str).join(' ').slice(0, 1500), firstItems: tc.items.slice(0, 12).map(i => [i.str, Math.round(i.transform[4]), Math.round(i.transform[5])]) };
}, Number(pageNo));
console.log(JSON.stringify(info, null, 1));
await page.locator('canvas').screenshot({ path: out, type: 'jpeg', quality: 60 });
await browser.close();
