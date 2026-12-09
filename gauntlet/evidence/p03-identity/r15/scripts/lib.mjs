import { chromium } from "playwright";
import { writeFileSync, appendFileSync, mkdirSync } from "node:fs";

export const BASE = process.env.BASE ?? "http://localhost:20350";
export const EV = "/home/shan/evidence-staging/p03-identity/r15";
mkdirSync(`${EV}/walks`, { recursive: true });
export const PASS = "Demo-Pass-2026";

export function logger(name) {
  const file = `${EV}/walks/${name}.txt`;
  writeFileSync(file, `# ${name} ${new Date().toISOString()}\n`);
  return (...a) => { const l = a.join(" "); console.log(l); appendFileSync(file, l + "\n"); };
}

let lastSignIns = [];
export async function pace() {
  for (;;) {
    const now = Date.now();
    lastSignIns = lastSignIns.filter((t) => now - t < 61000);
    if (lastSignIns.length < 15) break;
    await new Promise((r) => setTimeout(r, 2000));
  }
  lastSignIns.push(Date.now());
}

export async function browser() { return chromium.launch(); }

export async function fresh(b, lang = "en", width = 1440) {
  const ctx = await b.newContext({ baseURL: BASE, viewport: { width, height: 900 }, locale: lang === "ar" ? "ar-AE" : "en-US" });
  const page = await ctx.newPage();
  await page.goto("/");
  await page.evaluate((l) => { localStorage.clear(); localStorage.setItem("erp.language", l); }, lang);
  await page.goto("/");
  await page.locator('input[name="email"]').waitFor();
  return { ctx, page };
}

export async function signIn(page, email, secret = PASS) {
  await pace();
  const f = page.locator('input[name="email"]');
  await f.focus();
  await page.keyboard.type(email);
  await page.keyboard.press("Tab");
  await page.keyboard.type(secret);
  await page.keyboard.press("Enter");
  await page.locator('nav').first().waitFor({ timeout: 30000 });
}

export async function shot(page, name) {
  await page.screenshot({ path: `${EV}/${name}.jpg`, type: "jpeg", quality: 60 });
}
