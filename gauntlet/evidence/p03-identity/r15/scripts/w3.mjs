// W3: lockout and unblock, sign-in history seen by an auditor (identity.signIns.read only), reset password,
// deactivate and reactivate, per-user language and default company. UI by keyboard, checked through the API.
import { request } from "playwright";
import { browser, fresh, signIn, logger, shot, pace, BASE, PASS } from "./lib.mjs";
const log = logger("w3-lockout-history-reset-deactivate");
const b = await browser();
const tag = Math.random().toString(36).slice(2, 6);
const H = { "X-Erp-Request": "1" };
async function api(email, password = PASS) {
  await pace();
  const c = await request.newContext({ baseURL: BASE, extraHTTPHeaders: H });
  const r = await c.post("/api/auth/sign-in", { data: { email, password, workspace: "alnoor" } });
  return { c, status: r.status() };
}
async function trySignIn(email, password) {
  await pace();
  const c = await request.newContext({ baseURL: BASE, extraHTTPHeaders: H });
  const r = await c.post("/api/auth/sign-in", { data: { email, password, workspace: "alnoor" } });
  const s = r.status(); await c.dispose(); return s;
}
try {
  const { c: admin } = await api("admin@alnoor.example");
  const roles = (await (await admin.get("/api/identity/roles?take=50")).json()).items;
  const ro = roles.find((r) => r.nameEn === "Read-only");
  const target = `crit.lock.${tag}@alnoor.example`;
  const tu = await (await admin.post("/api/identity/users", { data: { email: target, displayName: `Crit Lock ${tag}`, language: "en", password: "Target-Pass-2026x", mustChangePassword: false, roleIds: [ro.id] } })).json();
  const audRole = await (await admin.post("/api/identity/roles", { data: { nameEn: `Crit auditor ${tag}`, nameAr: `مدقق ${tag}`, permissions: ["identity.users.read", "identity.signIns.read"] } })).json();
  const aud = `crit.aud.${tag}@alnoor.example`;
  await admin.post("/api/identity/users", { data: { email: aud, displayName: `Crit Auditor ${tag}`, language: "en", password: "Auditor-Pass-2026x", mustChangePassword: false, roleIds: [audRole.id] } });
  log("target user", tu.id, "auditor role", audRole.id);
  log("target signs in:", await trySignIn(target, "Target-Pass-2026x"));
  const fails = [];
  for (let i = 0; i < 6; i++) fails.push(await trySignIn(target, "wrong-" + i));
  log("6 wrong passwords:", fails.join(","));
  log("correct password while paused:", await trySignIn(target, "Target-Pass-2026x"));
  const hist = await (await admin.get(`/api/identity/users/${tu.id}/sign-ins?take=20`)).json();
  log("history total", hist.total, "paused", JSON.stringify(hist.paused.map((p) => p.kind)));

  // Auditor: sees the history but is offered no unblock, no device approval; API refuses them.
  const { page: ap } = await fresh(b, "en");
  await signIn(ap, aud, "Auditor-Pass-2026x");
  await ap.goto(`/identity/users`);
  const sb = ap.getByRole("searchbox", { name: "Search by name, initials or e-mail" });
  await sb.waitFor(); await sb.fill(`crit.lock.${tag}`); await ap.waitForTimeout(800); await sb.press("Enter");
  await ap.getByRole("tab", { name: "Sign-in history" }).click();
  await ap.waitForTimeout(1200);
  log("auditor sees paused notice:", await ap.locator(".id-notice.warn").count(), "unblock buttons:", await ap.getByRole("button", { name: "Allow sign-in again" }).count(), "device form:", await ap.locator(".id-device-approval").count(), "Let it in:", await ap.getByRole("button", { name: "Let it in" }).count());
  await ap.keyboard.press("Control+k"); await ap.waitForTimeout(400); await ap.keyboard.type("device"); await ap.waitForTimeout(600);
  log("auditor palette for 'device':", (await ap.locator("[role=option]").allInnerTexts()).join(" | ").slice(0, 300));
  await ap.keyboard.press("Escape");
  await shot(ap, "08-auditor-history-en");
  const auc = ap.context().request;
  log("auditor POST unblock:", (await auc.post(`/api/identity/users/${tu.id}/unblock`, { headers: H })).status(), "approve device:", (await auc.post(`/api/identity/users/${tu.id}/devices/approve`, { headers: H, data: { code: "ABCD-EFGH" } })).status());

  // Admin: unblock by keyboard in the history tab.
  const { page } = await fresh(b, "en");
  await signIn(page, "admin@alnoor.example");
  await page.goto("/identity/users");
  const s2 = page.getByRole("searchbox", { name: "Search by name, initials or e-mail" });
  await s2.waitFor(); await s2.fill(`crit.lock.${tag}`); await page.waitForTimeout(800); await s2.press("Enter");
  await page.getByRole("tab", { name: "Sign-in history" }).click();
  await page.waitForTimeout(1200);
  log("admin: unblock buttons:", await page.getByRole("button", { name: "Allow sign-in again" }).count(), "device form:", await page.locator(".id-device-approval").count());
  await shot(page, "09-admin-history-paused-en");
  await page.keyboard.press("Control+k"); await page.waitForTimeout(400); await page.keyboard.type("device"); await page.waitForTimeout(600);
  log("admin palette for 'device' (control):", (await page.locator("[role=option]").allInnerTexts()).join(" | ").slice(0, 300));
  await page.keyboard.press("Escape");
  await page.getByRole("button", { name: "Allow sign-in again" }).focus();
  await page.keyboard.press("Enter");
  await page.waitForTimeout(1200);
  log("after unblock, correct password:", await trySignIn(target, "Target-Pass-2026x"));

  // Reset password from the panel: a new set-up code; the old password stops working.
  await page.getByRole("tab", { name: "Details" }).click();
  log("reset buttons on Details:", await page.getByRole("button", { name: /Reset password/ }).allInnerTexts());
  await page.getByRole("button", { name: "Reset password…" }).focus();
  await page.keyboard.press("Enter");
  await page.waitForTimeout(400);
  await page.getByRole("button", { name: "Reset password", exact: true }).focus();
  await page.keyboard.press("Enter");
  await page.waitForTimeout(1200);
  const code = (await page.getByTestId("setup-code").textContent({ timeout: 5000 }).catch(() => "")).trim();
  log("reset code shown:", /^[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}$/.test(code), "old password now:", await trySignIn(target, "Target-Pass-2026x"), "code signs in (must change):", await trySignIn(target, code));

  // Deactivate from Details (Active box), Ctrl+Enter; then reactivate.
  const active = page.getByRole("checkbox", { name: "Active" });
  await active.focus(); await page.keyboard.press("Space"); await page.keyboard.press("Control+Enter"); await page.waitForTimeout(1500);
  let u = await (await admin.get(`/api/identity/users/${tu.id}`)).json();
  log("after uncheck+save isActive:", u.isActive, "sign-in with code:", await trySignIn(target, code));
  await active.focus(); await page.keyboard.press("Space"); await page.keyboard.press("Control+Enter"); await page.waitForTimeout(1500);
  u = await (await admin.get(`/api/identity/users/${tu.id}`)).json();
  log("after recheck+save isActive:", u.isActive);

  // Per-user language and default company (API, as the screen saves them).
  const comps = await (await admin.get(`/api/identity/companies`)).json();
  const list = comps.items ?? comps;
  const dc = await (await admin.get(`/api/identity/users/${tu.id}/default-company`)).json();
  const put = await admin.put(`/api/identity/users/${tu.id}/default-company`, { data: { companyId: list[1]?.id ?? list[0].id, version: dc.version } });
  log("companies:", list.length, "PUT default-company:", put.status());
  const full = await (await admin.get(`/api/identity/users/${tu.id}`)).json();
  const pu = await admin.put(`/api/identity/users/${tu.id}`, { data: { ...full, language: "ar" } });
  log("PUT language ar:", pu.status(), "now:", (await (await admin.get(`/api/identity/users/${tu.id}`)).json()).language);
  log("RESULT ok");
} catch (e) { log("FAIL", e.message.split("\n")[0]); } finally { await b.close(); }
