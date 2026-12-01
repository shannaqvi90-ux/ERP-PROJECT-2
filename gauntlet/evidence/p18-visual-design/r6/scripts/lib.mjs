import { chromium } from "playwright-core";
export const BASE = process.env.BASE ?? "http://localhost:21850";
export const OUT = "/home/shan/evidence-staging/p18-visual-design/r6";
export async function open({ width = 1440, height = 900, colorScheme = "dark" } = {}) {
  const browser = await chromium.launch({ executablePath: process.env.CHROME ?? `${process.env.HOME}/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome` });
  const context = await browser.newContext({ viewport: { width, height }, colorScheme });
  const page = await context.newPage();
  const errors = [];
  page.on("pageerror", (e) => errors.push("pageerror " + e.message));
  page.on("response", (r) => { if (r.status() >= 500) errors.push(`${r.status()} ${r.url()}`); });
  return { browser, context, page, errors };
}
export async function signIn(page, email, secret = "Demo-Pass-2026") {
  await page.goto(BASE + "/");
  const f = page.locator('input[name="email"]');
  await f.waitFor();
  await f.focus();
  await page.keyboard.type(email);
  await page.keyboard.press("Tab");
  await page.keyboard.type(secret);
  await page.keyboard.press("Enter");
  await page.waitForSelector("main, [role=main]", { timeout: 30000 });
  await page.waitForTimeout(1500);
}
export async function shot(page, name) {
  await page.screenshot({ path: `${OUT}/${name}.jpg`, type: "jpeg", quality: 70 });
}
