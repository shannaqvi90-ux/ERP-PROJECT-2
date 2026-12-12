// Critic walkthrough of p17 in a real browser (Chromium), by keyboard, English and Arabic.
import { chromium } from "/home/shan/critic/p17-module-switching-r4/gauntlet/compare/node_modules/playwright-core/index.mjs";
const APP = "http://localhost:21750", OP = "http://localhost:21752", PW = "Demo-Pass-2026";
const OUT = "/home/shan/evidence-staging/p17-module-switching/r4/browser";
const log = [];
const note = (s) => { console.log(s); log.push(s); };
const browser = await chromium.launch({ executablePath: process.env.HOME + "/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome" });
const errors = [];
async function ctx() {
  const c = await browser.newContext({ viewport: { width: 1440, height: 900 } });
  const p = await c.newPage();
  p.on("console", (m) => { if (m.type() === "error") errors.push(`${p.url()} console: ${m.text()}`); });
  p.on("response", (r) => { if (r.status() >= 500) errors.push(`${r.status()} ${r.url()}`); });
  return [c, p];
}
async function signIn(p, email) {
  await p.goto(APP + "/");
  await p.locator('input[name="email"]').waitFor();
  await p.locator('input[name="email"]').focus();
  await p.keyboard.type(email); await p.keyboard.press("Tab"); await p.keyboard.type(PW); await p.keyboard.press("Enter");
  await p.waitForURL((u) => !u.pathname.includes("sign-in"), { timeout: 20000 }).catch(() => {});
  await p.waitForTimeout(1500);
}
async function palette(p, text) {
  await p.keyboard.press("Control+k"); await p.waitForTimeout(400);
  await p.keyboard.type(text); await p.waitForTimeout(900);
  const opts = await p.locator('[role="option"]').allInnerTexts().catch(() => []);
  return opts;
}
const shot = (p, name) => p.screenshot({ path: `${OUT}/${name}.jpg`, type: "jpeg", quality: 60 });

// 1. Tenant with the module on, English
{
  const [c, p] = await ctx();
  await signIn(p, "admin@alnoor.example");
  let opts = await palette(p, "plan");
  note(`A-en palette 'plan': ${JSON.stringify(opts.slice(0, 5))}`);
  await p.keyboard.press("Enter"); await p.waitForTimeout(1500);
  note(`A-en after Enter url=${p.url()} h1=${await p.locator("main h1").first().innerText().catch(() => "?")}`);
  note(`A-en plan text: ${(await p.locator("main").innerText()).replace(/\s+/g, " ").slice(0, 700)}`);
  await shot(p, "on-en-plan");
  opts = await palette(p, "notes");
  note(`A-en palette 'notes': ${JSON.stringify(opts.slice(0, 5))}`);
  await p.keyboard.press("Enter"); await p.waitForTimeout(1500);
  note(`A-en notes url=${p.url()} h1=${await p.locator("main h1").first().innerText().catch(() => "?")}`);
  const nav = await p.locator("nav").first().innerText().catch(() => "");
  note(`A-en nav has Team notes: ${nav.includes("Team notes")}`);
  await c.close();
}
// 2. Arabic admin of the same tenant
{
  const [c, p] = await ctx();
  await signIn(p, "admin.ar@alnoor.example");
  note(`A-ar dir=${await p.locator("html").getAttribute("dir")}`);
  let opts = await palette(p, "الخطة");
  note(`A-ar palette 'الخطة': ${JSON.stringify(opts.slice(0, 5))}`);
  await p.keyboard.press("Enter"); await p.waitForTimeout(1500);
  const txt = (await p.locator("main").innerText()).replace(/\s+/g, " ");
  note(`A-ar plan url=${p.url()} text: ${txt.slice(0, 600)}`);
  note(`A-ar latin words in plan main: ${JSON.stringify((txt.match(/[A-Za-z]{3,}/g) || []).slice(0, 20))}`);
  await shot(p, "on-ar-plan");
  opts = await palette(p, "ملاحظات");
  note(`A-ar palette 'ملاحظات': ${JSON.stringify(opts.slice(0, 5))}`);
  await c.close();
}
// 3. Tenant with the module off
{
  const [c, p] = await ctx();
  await signIn(p, "admin@gulfsteel.example");
  const opts = await palette(p, "notes");
  note(`B-en palette 'notes': ${JSON.stringify(opts)}`);
  await p.keyboard.press("Escape");
  const nav = await p.locator("nav").first().innerText().catch(() => "");
  note(`B-en nav has Team notes: ${nav.includes("Team notes")}`);
  await p.goto(APP + "/demo/notes"); await p.waitForTimeout(1500);
  note(`B-en /demo/notes main: ${(await p.locator("main").innerText()).replace(/\s+/g, " ").slice(0, 200)}`);
  await shot(p, "off-en-notes-url");
  await p.goto(APP + "/no/such/page"); await p.waitForTimeout(1200);
  note(`B-en /no/such/page main: ${(await p.locator("main").innerText()).replace(/\s+/g, " ").slice(0, 200)}`);
  await p.goto(APP + "/platform/plan"); await p.waitForTimeout(1500);
  note(`B-en plan: ${(await p.locator("main").innerText()).replace(/\s+/g, " ").slice(0, 500)}`);
  await shot(p, "off-en-plan");
  await c.close();
}
console.log("ERRORS", JSON.stringify(errors));
import("fs").then((fs) => fs.writeFileSync(`${OUT}/walk-tenant.txt`, log.join("\n") + "\nERRORS " + JSON.stringify(errors, null, 1)));
await browser.close();
