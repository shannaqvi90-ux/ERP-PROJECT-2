// W4 (Arabic, keyboard): find one user among 100,000 by Arabic name, open, see Arabic panel.
import { browser, fresh, signIn, logger, shot } from "./lib.mjs";
const log = logger("w4-find-user-ar");
const b = await browser();
try {
  const { page } = await fresh(b, "ar");
  await signIn(page, "admin.ar@alnoor.example");
  await page.locator("main h1").click();
  await page.keyboard.press("g"); await page.keyboard.press("u");
  await page.locator("table tbody tr").first().waitFor();
  log("focused:", await page.evaluate(() => document.activeElement?.getAttribute("aria-label")));
  log("count text:", (await page.locator("main").innerText()).match(/[\d٠-٩,٬]+ مستخدم[^\n]*/)?.[0]);
  const t0 = Date.now();
  await page.keyboard.type("ماجد أنيل بيلاي");
  await page.waitForFunction(() => document.querySelectorAll("table tbody tr").length === 1, null, { timeout: 10000 });
  log("rows after typing Arabic name:", await page.locator("table tbody tr").count(), "ms:", Date.now() - t0);
  await page.keyboard.press("Enter");
  await page.locator("aside h2").waitFor();
  log("opened:", await page.locator("aside h2").innerText());
  log("tabs:", (await page.getByRole("tab").allInnerTexts()).join(" | "));
  await shot(page, "11-find-user-ar");
  log("RESULT ok");
} catch (e) { log("FAIL", e.message.split("\n")[0]); } finally { await b.close(); }
