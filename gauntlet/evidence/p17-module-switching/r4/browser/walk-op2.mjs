import { chromium } from "/home/shan/critic/p17-module-switching-r4/gauntlet/compare/node_modules/playwright-core/index.mjs";
const OP = "http://localhost:21752", PW = "Demo-Pass-2026", OUT = "/home/shan/evidence-staging/p17-module-switching/r4/browser";
const log = []; const note = (s) => { console.log(s); log.push(s); };
const browser = await chromium.launch({ executablePath: process.env.HOME + "/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome" });
const c = await browser.newContext({ viewport: { width: 1440, height: 900 } }); const p = await c.newPage();
const reqs = []; p.on("request", (r) => { if (r.method() === "POST") reqs.push(`${r.url()} ${r.postData()}`); });
await p.goto(OP + "/"); await p.getByLabel("E-mail address").waitFor();
await p.keyboard.type("operator@platform.example"); await p.keyboard.press("Tab"); await p.keyboard.type(PW); await p.keyboard.press("Enter");
await p.locator("main h1").filter({ hasText: "Workspaces" }).waitFor();
await p.keyboard.press("/"); await p.keyboard.type("gulf"); await p.keyboard.press("ArrowDown"); await p.keyboard.press("Enter");
const panel = p.getByRole("dialog"); await panel.getByText("Active users").waitFor();
const row = async () => (await panel.locator("table").first().innerText()).replace(/\s+/g, " ");
note(`before: ${await row()}`);
await p.keyboard.press("Tab"); note(`focused: ${await p.evaluate(() => document.activeElement?.textContent)}`);
await p.keyboard.press("Enter");
for (const ms of [300, 1000, 3000]) { await p.waitForTimeout(ms); note(`after ${ms}ms: ${await row()} | focused: ${await p.evaluate(() => document.activeElement?.tagName + ":" + document.activeElement?.textContent?.slice(0, 40))}`); }
await p.screenshot({ path: `${OUT}/console-en-after-on-stale.jpg`, type: "jpeg", quality: 60 });
note(`list row: ${(await p.locator("main table.operator-workspaces").innerText()).replace(/\s+/g, " ").slice(0, 400)}`);
await p.keyboard.press("Escape"); await p.waitForTimeout(500);
note(`dialogs after Escape: ${await panel.count()}`);
// reopen: fresh state
await p.keyboard.press("/"); await p.keyboard.press("Control+a"); await p.keyboard.type("gulf"); await p.keyboard.press("ArrowDown"); await p.keyboard.press("Enter");
await panel.getByText("Active users").waitFor(); await p.waitForTimeout(800);
note(`reopened: ${await row()}`);
note(`POSTs: ${JSON.stringify(reqs)}`);
(await import("fs")).writeFileSync(`${OUT}/walk-operator-2.txt`, log.join("\n"));
await browser.close();
