// W2 (AR, keyboard): Arabic admin builds a role in the matrix (search + select all shown), edits it, copies it, deletes the copy.
import { browser, fresh, signIn, shot, log, saveLog, focused } from './lib.mjs';
const b = await browser();
const { page } = await fresh(b, 'ar');
await signIn(page, 'admin.ar@alnoor.example');
await page.locator('header').first().waitFor();
await page.waitForTimeout(1500);
log('dir:', await page.locator('html').getAttribute('dir'), 'lang:', await page.locator('html').getAttribute('lang'));
await page.keyboard.press('Escape');
await page.keyboard.press('g'); await page.keyboard.press('r');
await page.locator('table tbody tr').first().waitFor();
log('url after G R:', page.url(), 'focus:', await focused(page));
await page.keyboard.press('Alt+n');
log('after Alt+N focus:', await focused(page));
const stamp = Date.now().toString(36);
await page.keyboard.type(`Store clerk ${stamp}`);
await page.keyboard.press('Tab');
log('after Tab focus:', await focused(page));
await page.keyboard.type(`أمين المخزن ${stamp}`);
// move to the permission search by Tab, counting presses
let n = 0;
for (; n < 12; n++) { const f = await focused(page); if (/searchbox|بحث/.test(f) && /input/.test(f)) break; await page.keyboard.press('Tab'); }
log(`Tabs to permission search: ${n}; focus:`, await focused(page));
await page.keyboard.type('عرض');
await page.waitForTimeout(400);
const shown = await page.locator('aside input[type=checkbox]:visible').count();
log('checkboxes shown after search عرض:', shown);
let m = 0;
for (; m < 6; m++) { await page.keyboard.press('Tab'); const f = await focused(page); if (/تحديد|اختيار|كل/.test(f) && /button/.test(f)) break; }
log(`Tabs to bulk button: ${m + 1}; focus:`, await focused(page));
await page.keyboard.press('Enter');
await page.waitForTimeout(300);
const checked = await page.locator('aside input[type=checkbox]:checked').count();
log('checked after select all shown:', checked);
await shot(page, '05-role-matrix-search-select-all-ar.jpg');
await page.keyboard.press('Control+Enter');
await page.waitForTimeout(1200);
log('status after save:', (await page.locator('[role=status], .toast, [role=alert]').allInnerTexts()).join(' | ').slice(0, 300));
// edit: untick one and save
const box = page.locator('aside input[type=checkbox]:checked').first();
const lbl = await box.getAttribute('aria-label');
await box.focus(); await page.keyboard.press('Space');
await page.keyboard.press('Control+Enter');
await page.waitForTimeout(1200);
log(`edited (unticked ${lbl}); status:`, (await page.locator('[role=status], [role=alert]').allInnerTexts()).join(' | ').slice(0, 300));
// copy by palette
await page.keyboard.press('Control+k');
await page.keyboard.type('نسخ');
await page.waitForTimeout(700);
log('palette options:', (await page.locator('[role=option]').allInnerTexts()).slice(0, 6).join(' / '));
await page.keyboard.press('Enter');
await page.waitForTimeout(700);
log('after palette copy focus:', await focused(page));
await page.keyboard.press('Enter');
await page.waitForTimeout(1200);
log('status after copy:', (await page.locator('[role=status], [role=alert]').allInnerTexts()).join(' | ').slice(0, 300));
await shot(page, '06-role-copied-ar.jpg');
// delete the copy by palette
await page.keyboard.press('Control+k');
await page.keyboard.type('حذف');
await page.waitForTimeout(700);
log('palette options:', (await page.locator('[role=option]').allInnerTexts()).slice(0, 6).join(' / '));
await page.keyboard.press('Enter');
await page.waitForTimeout(600);
log('after palette delete focus:', await focused(page));
await page.keyboard.press('Enter');
await page.waitForTimeout(1200);
log('status after delete:', (await page.locator('[role=status], [role=alert]').allInnerTexts()).join(' | ').slice(0, 300));
saveLog('w2-roles-ar.txt');
await b.close();
