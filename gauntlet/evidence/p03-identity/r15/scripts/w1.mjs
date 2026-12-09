// W1 (English, keyboard): admin creates a user with the read-only role; the user signs in with the set-up code,
// sees no write actions, the API refuses writes; admin sees effective permissions and sign-in history.
import { browser, fresh, signIn, logger, shot, pace } from "./lib.mjs";
const log = logger("w1-restricted-user-en");
const b = await browser();
const tag = Math.random().toString(36).slice(2, 7);
const local = `crit.clerk.${tag}`;
const email = `${local}@alnoor.example`;
try {
  const { page } = await fresh(b, "en");
  await signIn(page, "admin@alnoor.example");
  await page.locator("main h1").click();
  await page.keyboard.press("g"); await page.keyboard.press("u");
  await page.locator("table tbody tr").first().waitFor();
  log("G U opened:", page.url());
  const focused = await page.evaluate(() => document.activeElement?.getAttribute("aria-label"));
  log("focus on arrival:", focused);
  const total = await page.locator("main").innerText();
  log("list header text contains 100,0:", /100[,.]?0\d\d/.test(total));
  await page.keyboard.press("Alt+n");
  await page.keyboard.type(local);
  await page.keyboard.press("Tab");
  log("email:", await page.locator('input[name="email"]').inputValue(), "name:", await page.locator('input[name="displayName"]').inputValue());
  await page.keyboard.press("Alt+o");
  await page.keyboard.type("read-only");
  await page.keyboard.press("Enter");
  log("read-only checked:", await page.getByRole("checkbox", { name: /Read-only/ }).isChecked());
  await shot(page, "01-new-user-restricted-en");
  await page.keyboard.press("Control+Enter");
  const code = (await page.getByTestId("setup-code").textContent({ timeout: 15000 })).trim();
  log("setup code shown:", /^[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}$/.test(code));
  await shot(page, "02-setup-code-en");

  const c2 = await b.newContext({ baseURL: process.env.BASE ?? "http://localhost:20350", viewport: { width: 1440, height: 900 } });
  const clerk = await c2.newPage();
  await pace();
  await clerk.goto(`/?email=${encodeURIComponent(email)}`);
  await clerk.locator('input[name="password"]').waitFor();
  await clerk.keyboard.type(code); await clerk.keyboard.press("Enter");
  await clerk.locator('input[name="newPassword"]').waitFor();
  await clerk.keyboard.type("Clerk-Own-Pass-2026"); await clerk.keyboard.press("Tab");
  await clerk.keyboard.type("Clerk-Own-Pass-2026"); await clerk.keyboard.press("Enter");
  await clerk.getByRole("button", { name: "Sign out" }).waitFor();
  log("restricted user signed in after choosing password");
  await clerk.locator("main h1").click();
  await clerk.keyboard.press("g"); await clerk.keyboard.press("u");
  await clerk.locator("table tbody tr").first().waitFor();
  log("New user buttons:", await clerk.getByRole("button", { name: "New user" }).count());
  await clerk.locator("table tbody tr").nth(2).click();
  await clerk.locator("aside h2").waitFor();
  log("Save buttons:", await clerk.getByRole("button", { name: "Save" }).count(), "Reset:", await clerk.getByRole("button", { name: "Reset password…" }).count());
  log("tabs offered:", (await clerk.getByRole("tab").allInnerTexts()).join(" | "));
  await shot(clerk, "03-restricted-user-view-en");
  for (const [m, u, d] of [["post", "/api/identity/users", { email: `x.${tag}@alnoor.example`, displayName: "X", language: "en", roleIds: [] }], ["post", "/api/identity/roles", { nameEn: "X" + tag, nameAr: "س", permissions: [] }]]) {
    const r = await clerk.request[m](u, { headers: { "X-Erp-Request": "1" }, data: d });
    log(`restricted ${m.toUpperCase()} ${u}:`, r.status());
  }
  await c2.close();

  await page.reload();
  const sb = page.getByRole("searchbox", { name: "Search by name, initials or e-mail" });
  await sb.fill(local);
  await page.waitForTimeout(800);
  log("rows for search:", await page.locator("table tbody tr").count());
  await sb.press("Enter");
  await page.getByRole("tab", { name: "What they can do" }).click();
  await page.waitForTimeout(500);
  log("effective view has View users:", await page.getByRole("cell", { name: "View users" }).count(), "Create users:", await page.getByRole("cell", { name: "Create users" }).count());
  await shot(page, "04-effective-permissions-en");
  await page.getByRole("tab", { name: "Sign-in history" }).click();
  await page.waitForTimeout(500);
  log("history has Signed in:", await page.getByText("Signed in", { exact: true }).count());
  await shot(page, "05-sign-in-history-en");
  log("RESULT ok");
} catch (e) { log("FAIL", e.message.split("\n")[0]); } finally { await b.close(); }
