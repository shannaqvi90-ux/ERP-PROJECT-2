import { chromium } from "/home/shan/critic/p17-module-switching-r4/gauntlet/compare/node_modules/playwright-core/index.mjs";
const APP = "http://localhost:21750", OP = "http://localhost:21752", PW = "Demo-Pass-2026";
const OUT = "/home/shan/evidence-staging/p17-module-switching/r4/browser";
const log = []; const note = (s) => { console.log(s); log.push(s); };
const browser = await chromium.launch({ executablePath: process.env.HOME + "/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome" });
const errors = [];
const c = await browser.newContext({ viewport: { width: 1440, height: 900 }, acceptDownloads: true });
const p = await c.newPage();
p.on("console", (m) => { if (m.type() === "error") errors.push(`console: ${m.text()}`); });
p.on("response", (r) => { if (r.status() >= 500) errors.push(`${r.status()} ${r.url()}`); });
const shot = (name) => p.screenshot({ path: `${OUT}/${name}.jpg`, type: "jpeg", quality: 60 });
let keys = 0; const type = async (s) => { await p.keyboard.type(s); keys += s.length; }; const press = async (k) => { await p.keyboard.press(k); keys++; };
const t0 = Date.now();
await p.goto(OP + "/");
await p.getByLabel("E-mail address").waitFor();
note(`focused on email: ${await p.evaluate(() => document.activeElement?.getAttribute("type") || document.activeElement?.tagName)}`);
await type("operator@platform.example"); await press("Tab"); await type(PW); await press("Enter");
await p.locator("main h1").filter({ hasText: "Workspaces" }).waitFor();
note(`list: ${(await p.locator("main table").innerText()).replace(/\s+/g, " ").slice(0, 500)}`);
await shot("console-en-list");
await press("/"); await type("gulf"); await press("ArrowDown"); await press("Enter");
const panel = p.getByRole("dialog"); await panel.waitFor(); await panel.getByText("Active users").waitFor();
note(`focus on open: ${await p.evaluate(() => document.activeElement?.tagName + " " + (document.activeElement?.textContent || "").slice(0, 40))}`);
note(`panel: ${(await panel.innerText()).replace(/\s+/g, " ").slice(0, 900)}`);
// Turn Team notes on: find the button and its keyboard reach
const btn = panel.getByRole("button", { name: /Turn Team notes on/ });
note(`turn-on button count: ${await btn.count()}`);
// reach it by Tab: count tabs from panel focus
let tabs = 0; for (; tabs < 40; tabs++) { const name = await p.evaluate(() => document.activeElement?.tagName === "BUTTON" ? document.activeElement.textContent : ""); if (/Turn Team notes on/.test(name)) break; await press("Tab"); }
note(`tabs to reach 'Turn Team notes on': ${tabs}`);
await press("Enter");
await panel.getByText(/Team notes is on/).waitFor({ timeout: 10000 }).catch(() => note("no 'is on' message"));
note(`after on: ${(await panel.innerText()).replace(/\s+/g, " ").slice(0, 300)}`);
await shot("console-en-module-on");
const tOn = Date.now();
note(`operator part: ${(tOn - t0) / 1000}s, keys ${keys}`);
// Tenant B user reaches the new screen
const c2 = await browser.newContext({ viewport: { width: 1440, height: 900 } }); const q = await c2.newPage();
q.on("response", (r) => { if (r.status() >= 500) errors.push(`${r.status()} ${r.url()}`); });
let k2 = 0;
await q.goto(APP + "/"); await q.locator('input[name="email"]').waitFor(); await q.locator('input[name="email"]').focus();
await q.keyboard.type("admin@gulfsteel.example"); await q.keyboard.press("Tab"); await q.keyboard.type(PW); await q.keyboard.press("Enter"); k2 += 23 + 1 + 14 + 1;
await q.waitForTimeout(1500);
await q.keyboard.press("Control+k"); await q.waitForTimeout(300); await q.keyboard.type("notes"); await q.waitForTimeout(800); k2 += 6;
note(`B palette after on: ${JSON.stringify(await q.locator('[role="option"]').allInnerTexts())}`);
await q.keyboard.press("Enter"); k2++;
await q.locator("main h1").filter({ hasText: "Team notes" }).waitFor({ timeout: 10000 }).catch(() => note("B notes h1 not seen"));
note(`B notes after on url=${q.url()} main=${(await q.locator("main").innerText()).replace(/\s+/g, " ").slice(0, 300)}`);
await q.screenshot({ path: `${OUT}/on-after-switch-b-notes.jpg`, type: "jpeg", quality: 60 });
note(`total turn-on-and-reach: ${(Date.now() - t0) / 1000}s, operator keys ${keys}, tenant keys ${k2}`);
// Arabic console
await p.keyboard.press("Escape"); await p.waitForTimeout(500);
await p.keyboard.press("Alt+l"); await p.waitForTimeout(800);
note(`console dir=${await p.locator("html").getAttribute("dir")} h1=${await p.locator("main h1").innerText()}`);
await p.locator("main h1").waitFor(); await p.waitForTimeout(500); await p.keyboard.press("/"); await p.keyboard.type("gulf"); await p.keyboard.press("ArrowDown"); await p.keyboard.press("Enter");
await panel.waitFor(); await p.waitForTimeout(1200);
const ar = (await panel.innerText()).replace(/\s+/g, " ");
note(`AR panel: ${ar.slice(0, 900)}`);
note(`AR panel latin words: ${JSON.stringify((ar.match(/[A-Za-z]{3,}/g) || []).slice(0, 30))}`);
await shot("console-ar-panel");
// Turn it off again in Arabic
const off = panel.getByRole("button", { name: /إيقاف|أوقف|تعطيل/ });
note(`AR off buttons: ${JSON.stringify(await panel.getByRole("button").allInnerTexts())}`);
console.log("ERRORS", JSON.stringify(errors));
(await import("fs")).writeFileSync(`${OUT}/walk-operator.txt`, log.join("\n") + "\nERRORS " + JSON.stringify(errors, null, 1));
await browser.close();
