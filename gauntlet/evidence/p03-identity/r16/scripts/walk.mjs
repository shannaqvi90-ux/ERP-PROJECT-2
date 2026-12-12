import pkg from "/home/shan/critic/p03-identity-r16/gauntlet/compare/node_modules/playwright-core/index.js"; const { chromium } = pkg;
const BASE = "http://localhost:20350";
const SHOTS = "/home/shan/evidence-staging/p03-identity/r16/shots";
const log = (...x) => console.log(...x);

async function signIn(page, email, pw = "Demo-Pass-2026") {
  await page.goto(BASE + "/");
  await page.waitForLoadState("networkidle");
  await page.fill('input[name="email"]', email);
  await page.fill('input[name="password"]', pw);
  await page.keyboard.press("Enter");
  await page.waitForLoadState("networkidle");
  await page.waitForTimeout(800);
}

const browser = await chromium.launch({ executablePath: process.env.PW_CHROMIUM });
try {
  // Walk 1: admin, English, users list + open a user by keyboard
  {
    const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
    const page = await ctx.newPage();
    await signIn(page, "admin@alnoor.example");
    await page.keyboard.press("g");
    await page.keyboard.press("u");
    await page.waitForTimeout(1000);
    const bodyText = await page.textContent("body");
    log("W1 users screen has a count:", /100[\s,]?0\d\d/.test(bodyText) || bodyText.includes("100,0"));
    await page.screenshot({ path: `${SHOTS}/01-users-list-en.png` });
    await ctx.close();
  }
  // Walk 2: read-only viewer, English, no write controls, open a user
  {
    const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
    const page = await ctx.newPage();
    await signIn(page, "viewer@alnoor.example");
    await page.keyboard.press("g");
    await page.keyboard.press("u");
    await page.waitForTimeout(1000);
    const txt = await page.textContent("body");
    log("W2 viewer sees 'New user' button:", /New user/i.test(txt));
    await page.screenshot({ path: `${SHOTS}/02-users-readonly-en.png` });
    // open first row
    const row = page.locator('[role="row"], tr').nth(2);
    await row.click().catch(() => {});
    await page.waitForTimeout(800);
    const txt2 = await page.textContent("body");
    log("W2 after opening user, has Save button:", /\bSave\b/.test(txt2), "has Reset:", /Reset password/i.test(txt2));
    await page.screenshot({ path: `${SHOTS}/03-user-readonly-detail-en.png` });
    await ctx.close();
  }
  // Walk 3: admin Arabic, roles screen + permission matrix
  {
    const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
    const page = await ctx.newPage();
    await signIn(page, "admin.ar@alnoor.example");
    const dir = await page.getAttribute("html", "dir");
    const lang = await page.getAttribute("html", "lang");
    log("W3 Arabic admin: html dir=", dir, "lang=", lang);
    await page.keyboard.press("g");
    await page.keyboard.press("r");
    await page.waitForTimeout(1200);
    const txt = await page.textContent("body");
    log("W3 roles screen Arabic text present:", /[؀-ۿ]/.test(txt));
    await page.screenshot({ path: `${SHOTS}/04-roles-ar.png` });
    // open a role to see the matrix
    const row = page.locator('[role="row"], tr').nth(1);
    await row.click().catch(() => {});
    await page.waitForTimeout(1000);
    await page.screenshot({ path: `${SHOTS}/05-role-matrix-ar.png` });
    await ctx.close();
  }
  // Walk 4: effective permissions / what they can do, English, open viewer user
  {
    const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
    const page = await ctx.newPage();
    await signIn(page, "admin@alnoor.example");
    await page.goto(BASE + "/identity/users?q=viewer@alnoor.example");
    await page.waitForLoadState("networkidle");
    await page.waitForTimeout(1200);
    const row = page.locator('[role="row"], tr').filter({ hasText: "viewer@alnoor" }).first();
    await row.click().catch(() => {});
    await page.waitForTimeout(800);
    const txt = await page.textContent("body");
    log("W4 'What they can do' tab present:", /What they can do|can do/i.test(txt));
    await page.screenshot({ path: `${SHOTS}/06-user-detail-en.png` });
    await ctx.close();
  }
} finally {
  await browser.close();
}
