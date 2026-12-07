// Critic's browser walk of the p17 screens (keyboard only after sign-in). Usage: node browse.mjs <email> <shotPrefix> [lang]
import { createRequire } from "node:module";
const require = createRequire("/home/shan/critic/p17-module-switching-r2/gauntlet/compare/package.json");
const { chromium } = require("playwright-core");
const BASE = process.env.BASE ?? "http://localhost:21750";
const [email, prefix, steps = "plan"] = process.argv.slice(2);
const SHOTS = "/home/shan/evidence-staging/p17-module-switching/r2/browser";
const exe = `${process.env.HOME}/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome`;
const browser = await chromium.launch({ executablePath: exe });
const page = await browser.newPage({ viewport: { width: 1366, height: 800 } });
const log = (...x) => console.log(`[${prefix}]`, ...x);
page.on("console", m => { if (m.type() === "error") log("console error:", m.text().slice(0, 200)); });
page.on("response", r => { if (r.status() >= 500) log("5xx", r.status(), r.url()); });
await page.goto(BASE + "/");
await page.waitForTimeout(800);
// sign in by keyboard
await page.keyboard.type(email);
await page.keyboard.press("Enter");
await page.waitForTimeout(500);
const pwd = page.locator('input[type="password"]');
if (await pwd.count()) { await pwd.first().focus(); }
await page.keyboard.type(process.env.PW ?? "Demo-Pass-2026");
await page.keyboard.press("Enter");
await page.waitForTimeout(2500);
log("after sign-in url", page.url(), "dir", await page.evaluate(() => document.documentElement.dir), "lang", await page.evaluate(() => document.documentElement.lang));
const nav = await page.evaluate(() => [...document.querySelectorAll("nav a, aside a")].map(a => a.textContent.trim()).filter(Boolean));
log("nav entries", JSON.stringify(nav));
for (const step of steps.split(",")) {
  if (step === "plan") {
    await page.keyboard.press("Control+k");
    await page.waitForTimeout(400);
    await page.keyboard.type(process.env.PLANQ ?? "plan");
    await page.waitForTimeout(800);
    const opts = await page.evaluate(() => [...document.querySelectorAll('[role="option"]')].map(o => o.textContent.trim()).slice(0, 8));
    log("palette options for plan", JSON.stringify(opts));
    await page.keyboard.press("Enter");
    await page.waitForTimeout(1500);
    log("plan url", page.url());
    log("plan text", (await page.locator("main").innerText()).replace(/\s+/g, " ").slice(0, 900));
    await page.screenshot({ path: `${SHOTS}/${prefix}-plan.jpg`, type: "jpeg", quality: 70, fullPage: true });
  }
  if (step === "notesq") {
    await page.keyboard.press("Control+k");
    await page.waitForTimeout(400);
    await page.keyboard.type(process.env.NOTESQ ?? "notes");
    await page.waitForTimeout(1200);
    const opts = await page.evaluate(() => [...document.querySelectorAll('[role="option"]')].map(o => o.textContent.trim()).slice(0, 8));
    log("palette options for notes", JSON.stringify(opts));
    await page.screenshot({ path: `${SHOTS}/${prefix}-palette-notes.jpg`, type: "jpeg", quality: 70 });
    await page.keyboard.press("Escape");
  }
  if (step === "notesurl") {
    await page.goto(BASE + "/demo/notes");
    await page.waitForTimeout(2000);
    log("direct /demo/notes", (await page.locator("body").innerText()).replace(/\s+/g, " ").slice(0, 400));
    await page.screenshot({ path: `${SHOTS}/${prefix}-notes-url.jpg`, type: "jpeg", quality: 70 });
  }
  if (step === "writenote") {
    await page.keyboard.press("Control+k");
    await page.waitForTimeout(400);
    await page.keyboard.type(process.env.NOTESQ ?? "notes");
    await page.waitForTimeout(1000);
    await page.keyboard.press("Enter");
    await page.waitForTimeout(1500);
    log("notes url", page.url());
    await page.keyboard.press("Alt+n"); await page.waitForTimeout(300);
    log("focused", await page.evaluate(() => document.activeElement?.outerHTML.slice(0, 160)));
    await page.keyboard.type(process.env.NOTE_TITLE ?? "Critic note");
    await page.keyboard.press("Tab");
    await page.keyboard.type("Body typed by keyboard");
    await page.keyboard.press("Control+Enter");
    await page.waitForTimeout(1200);
    log("notes text", (await page.locator("main").innerText()).replace(/\s+/g, " ").slice(0, 600));
    await page.screenshot({ path: `${SHOTS}/${prefix}-notes.jpg`, type: "jpeg", quality: 70, fullPage: true });
  }
  if (step === "help") {
    await page.locator("body").press("?");
    await page.waitForTimeout(800);
    const t = (await page.locator("body").innerText());
    log("help mentions notes", /notes|ملاحظات/i.test(t));
    await page.keyboard.press("Escape");
  }
}
await browser.close();
