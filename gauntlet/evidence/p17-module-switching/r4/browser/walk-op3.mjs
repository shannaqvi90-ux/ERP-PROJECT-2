// Repro: after a module switch in the operator console, which element has focus, does Escape close the panel, and what does the next key do.
import { chromium } from "/home/shan/critic/p17-module-switching-r4/gauntlet/compare/node_modules/playwright-core/index.mjs";
const OP = "http://localhost:21752", PW = "Demo-Pass-2026", OUT = "/home/shan/evidence-staging/p17-module-switching/r4/browser";
const log = []; const note = (s) => { console.log(s); log.push(s); };
const browser = await chromium.launch({ executablePath: process.env.HOME + "/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome" });
const p = await (await browser.newContext({ viewport: { width: 1440, height: 900 } })).newPage();
const posts = []; p.on("request", (r) => { if (r.method() === "POST" && r.url().includes("/modules")) posts.push(r.postData()); });
const focus = () => p.evaluate(() => { const a = document.activeElement; return `${a?.tagName}${a?.getAttribute("data-workspace") ? "[" + a.getAttribute("data-workspace") + "]" : ""} "${(a?.textContent || "").trim().slice(0, 30)}"`; });
await p.goto(OP + "/"); await p.getByLabel("E-mail address").waitFor();
await p.keyboard.type("operator@platform.example"); await p.keyboard.press("Tab"); await p.keyboard.type(PW); await p.keyboard.press("Enter");
await p.locator("main h1").filter({ hasText: "Workspaces" }).waitFor();
await p.keyboard.press("/"); await p.keyboard.type("gulf"); await p.keyboard.press("ArrowDown"); await p.keyboard.press("Enter");
const panel = p.getByRole("dialog"); await panel.getByText("Active users").waitFor();
await p.keyboard.press("Tab"); note(`1. focus before switch: ${await focus()}`);
await p.keyboard.press("Enter"); await p.waitForTimeout(1500); note(`2. after Enter (switch): focus ${await focus()}; POSTs ${JSON.stringify(posts)}`);
await p.keyboard.press("Escape"); await p.waitForTimeout(500); note(`3. after Escape: dialogs open ${await panel.count()}; focus ${await focus()}`);
await p.screenshot({ path: `${OUT}/console-escape-after-switch.jpg`, type: "jpeg", quality: 60 });
await p.keyboard.press("Tab"); note(`4. after Tab: focus ${await focus()}`);
await p.keyboard.press("Enter"); await p.waitForTimeout(1500); note(`5. after Enter: POSTs ${JSON.stringify(posts)}`);
// restore: gulfsteel demo off
const state = await p.request.get(OP + "/api/operator/workspaces/gulfsteel"); const mods = (await state.json()).workspace.modules; note(`6. gulfsteel modules now: ${JSON.stringify(mods)}`);
if (mods.includes("demo")) note(`restore off: ${(await p.request.post(OP + "/api/operator/workspaces/gulfsteel/modules", { headers: { "X-Erp-Request": "1" }, data: { module: "demo", on: false } })).status()}`);
(await import("fs")).writeFileSync(`${OUT}/walk-operator-3.txt`, log.join("\n"));
await browser.close();
