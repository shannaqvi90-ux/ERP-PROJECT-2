// Critic p14 r5: in the browser, a user whose role may read and create contacts but NOT update them changes an existing contact
// through the import's "update the record already there" choice. Run from gauntlet/compare of the critic clone.
// USER=<create-only e-mail> PW=<password> MATCH_EMAIL=<e-mail of an existing contact> node ui-createonly-update.mjs
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';
const require = createRequire(path.join(process.cwd(), 'package.json'));
const { chromium } = require('playwright-core');
const { findChromium } = await import(path.join(process.cwd(), 'lib/browser.mjs'));
const BASE = process.env.BASE || 'http://localhost:21450';
const OUT = '/home/shan/evidence-staging/p14-import-export/r5';
const file = path.join(OUT, 'createonly-update.csv');
fs.writeFileSync(file, `Name,Email,City\r\nWhatever,${process.env.MATCH_EMAIL},Changed In Browser\r\n`);
const browser = await chromium.launch({ executablePath: findChromium(), headless: true });
const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
const page = await ctx.newPage();
await page.goto(BASE + '/');
await page.locator('input[name="email"]:focus').waitFor();
await page.keyboard.type(process.env.USER); await page.keyboard.press('Tab'); await page.keyboard.type(process.env.PW); await page.keyboard.press('Enter');
await page.locator('nav').first().waitFor();
await page.goto(BASE + '/contacts/contacts');
await page.locator('[data-testid="import-open"]').waitFor();
await page.keyboard.press('Alt+i');
await page.locator('[data-testid="import-file"]').setInputFiles(file);
await page.locator('[data-testid="import-mapping"]').waitFor();
await page.waitForTimeout(500);
const checkButton = page.locator('[role="dialog"] button, dialog button').filter({ hasText: /^Check only$/ }).first();
await checkButton.focus(); await page.keyboard.press('Enter');
await page.locator('[data-testid="import-checked"], [data-testid="import-failed"]').first().waitFor({ timeout: 60000 });
console.log('checked:', (await page.locator('[data-testid="import-checked"], [data-testid="import-failed"]').first().innerText()).replace(/\s+/g, ' '));
const dup = page.locator('[data-testid="import-on-duplicate"]');
console.log('duplicate choices offered to the create-only user:', JSON.stringify(await dup.locator('option').allTextContents()));
const offered = await dup.locator('option').evaluateAll(os => os.map(o => o.value));
await page.screenshot({ path: path.join(OUT, '07-en-create-only-user-duplicate-choices.jpg'), type: 'jpeg', quality: 60 });
if (!offered.includes('update')) { console.log('RESULT: the update choice is not offered to the create-only user'); await browser.close(); process.exit(0); }
await dup.focus(); await dup.selectOption('update');
await page.locator('[data-testid="import-run"]').focus(); await page.keyboard.press('Enter');
await page.locator('[data-testid="import-done"], [data-testid="import-failed"]').first().waitFor({ timeout: 60000 });
console.log('done:', (await page.locator('[data-testid="import-done"], [data-testid="import-failed"]').first().innerText()).replace(/\s+/g, ' '));
await page.screenshot({ path: path.join(OUT, '09-en-create-only-user-updates-by-import.jpg'), type: 'jpeg', quality: 60 });
await browser.close();
