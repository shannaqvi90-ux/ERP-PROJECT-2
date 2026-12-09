// Tenant A's admin registers tenant B's admin's e-mail as a user of A (an invitation, no password known to anyone),
// then B's admin signs in to B on B's own domain in a browser with a distinctive user agent.
// Question: does tenant A's sign-in history now show B's sign-in (time, address, browser)?
import { request, chromium } from "playwright";
import { logger, BASE, PASS, EV, pace } from "./lib.mjs";
const log = logger("g1-sign-in-trace-a-sees-b");
const H = { "X-Erp-Request": "1" };
const victim = "admin@gulfsteel.example";
const ua = `VictimBrowser/9.9 (gulfsteel-ceo-laptop-${Date.now()})`;
await pace();
const A = await request.newContext({ baseURL: BASE, extraHTTPHeaders: H });
log("A admin signs in:", (await A.post("/api/auth/sign-in", { data: { email: "admin@alnoor.example", password: PASS, workspace: "alnoor" } })).status());
let mine = (await (await A.get(`/api/identity/users?search=${encodeURIComponent(victim)}&take=5`)).json()).items.find((x) => x.email === victim);
if (!mine) {
  const r = await A.post("/api/identity/users", { data: { email: victim, displayName: "Watcher target", language: "en", roleIds: [] } });
  log("A creates an invited user with B admin's e-mail:", r.status());
  mine = await r.json();
} else log("A already holds a user with that e-mail:", mine.id);
const before = (await (await A.get(`/api/identity/users/${mine.id}/sign-ins?take=50`)).json()).items.length;

// B's admin signs in to B in a browser on B's domain, typing as anyone would.
const b = await chromium.launch();
const ctx = await b.newContext({ baseURL: BASE, userAgent: ua });
const page = await ctx.newPage();
await page.goto("/?domain=gulfsteel.example");
await page.locator('input[name="email"]').waitFor();
await pace();
await page.locator('input[name="email"]').focus();
await page.keyboard.type(victim); await page.keyboard.press("Tab"); await page.keyboard.type(PASS); await page.keyboard.press("Enter");
await page.locator("nav").first().waitFor({ timeout: 30000 });
const who = await (await page.request.get("/api/auth/session", { headers: H })).json();
log("B admin signed in to workspace:", who.tenant?.code ?? who.workspace?.code ?? JSON.stringify(who).match(/"code":"([^"]+)"/)?.[1], "user agent:", ua);
// B's own history of that sign-in
const bh = await (await page.request.get(`/api/identity/users/${who.user.id}/sign-ins?take=3`, { headers: H })).json();
log("B's own history, newest:", JSON.stringify(bh.items[0]));
await b.close();

// What tenant A now sees about its own user
const ah = await (await A.get(`/api/identity/users/${mine.id}/sign-ins?take=50`)).json();
log("A's history rows before:", before, "after:", ah.items.length);
const hit = ah.items.find((x) => x.userAgent === ua);
log("A's history row carrying B's browser:", JSON.stringify(hit ?? null));
log("LEAK:", !!hit);
// Screenshot of what A's admin sees on screen
const b2 = await chromium.launch();
const c2 = await b2.newContext({ baseURL: BASE, viewport: { width: 1440, height: 900 } });
const p2 = await c2.newPage();
await p2.goto("/"); await p2.evaluate(() => { localStorage.clear(); localStorage.setItem("erp.language", "en"); }); await p2.goto("/");
await pace();
await p2.locator('input[name="email"]').focus();
await p2.keyboard.type("admin@alnoor.example"); await p2.keyboard.press("Tab"); await p2.keyboard.type(PASS); await p2.keyboard.press("Enter");
await p2.locator("nav").first().waitFor();
await p2.goto("/identity/users");
const sb = p2.getByRole("searchbox", { name: "Search by name, initials or e-mail" });
await sb.waitFor(); await sb.fill(victim); await p2.waitForTimeout(800); await sb.press("Enter");
await p2.getByRole("tab", { name: "Sign-in history" }).click();
await p2.getByText("VictimBrowser", { exact: false }).first().waitFor({ timeout: 5000 }).catch(() => log("UA not shown as text on screen"));
await p2.screenshot({ path: `${EV}/10-tenant-a-sees-b-sign-in.jpg`, type: "jpeg", quality: 60 });
log("screen shows B's browser:", await p2.getByText("VictimBrowser", { exact: false }).count());
await b2.close();
