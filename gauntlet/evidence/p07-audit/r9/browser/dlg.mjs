// r9 critic: the Fields filter dialog: is there any way to reach a choice by typing? node dlg.mjs <en|ar> [shot]
import { open, OUT, txt } from './common.mjs';
const [lang, shot] = process.argv.slice(2);
const { browser, page, errors } = await open(lang);
await page.keyboard.press('g'); await page.keyboard.press('l');
await page.waitForSelector('[role="grid"] [role="row"] >> nth=3', { timeout: 30000 });
await page.locator(`[aria-label$=" ${lang === 'ar' ? 'الحقول' : 'Fields'}"]`).first().focus(); await page.keyboard.press('Enter'); await page.waitForTimeout(300);
await page.keyboard.press('Enter'); await page.waitForSelector('[role="dialog"]');
const d = page.locator('[role="dialog"]');
console.log('dialog head', txt(await d.innerText()).slice(0, 300));
console.log('focus at open', await page.evaluate(() => document.activeElement?.outerHTML.slice(0, 160)));
const foc = () => page.evaluate(() => { const a = document.activeElement; const l = a?.closest('label'); return (l?.innerText || a?.outerHTML.slice(0, 100) || '').trim().slice(0, 60); });
await page.keyboard.type('Cust', { delay: 50 }); await page.waitForTimeout(300);
console.log('after typing "Cust":', await foc());
await page.keyboard.press('End'); console.log('after End:', await foc());
await page.keyboard.press('ArrowDown'); console.log('after ArrowDown:', await foc());
if (shot) await d.screenshot({ path: `${OUT}/${shot}.jpg`, type: 'jpeg', quality: 60 });
console.log('errors', JSON.stringify(errors));
await browser.close();
