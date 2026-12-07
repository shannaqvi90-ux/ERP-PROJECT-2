// Read-only look at the shared Odoo reference rig: where an administrator finds which apps are installed
// and how many users are active. Nothing is installed or changed. Counts the critic's own actions.
import { createRequire } from "node:module";
const require = createRequire("/home/shan/critic/p17-module-switching-r2/gauntlet/compare/package.json");
const { chromium } = require("playwright-core");
const exe = `${process.env.HOME}/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome`;
const SHOTS = "/home/shan/evidence-staging/p17-module-switching/r2/browser";
const browser = await chromium.launch({ executablePath: exe });
const page = await browser.newPage({ viewport: { width: 1366, height: 800 } });
const log = (...x) => console.log("[odoo]", ...x);
let actions = 0;
await page.goto("http://localhost:8069/web/login");
await page.fill("#login", "admin"); await page.fill("#password", "admin"); await page.press("#password", "Enter");
await page.waitForTimeout(5000);
// Task A: which modules (apps) the company has: Apps menu, then the Installed filter
const t0 = Date.now();
await page.goto("http://localhost:8069/odoo/apps"); actions++; // stands for opening the Apps menu (one click from the home menu)
await page.waitForTimeout(2500);
log("apps url", page.url());
const facets = await page.evaluate(() => [...document.querySelectorAll(".o_searchview_facet")].map(f => f.textContent.trim()));
log("default facets", JSON.stringify(facets));
// The default Apps view filters 'Apps'; installed ones need the Installed filter from the search panel
const installed = page.locator(".o_search_panel, .o_searchview").getByText("Installed", { exact: false }).first();
if (await installed.count()) {
  await page.click(".o_searchview_dropdown_toggler").catch(() => {}); actions++;
  await page.waitForTimeout(800);
  const item = page.locator(".o_filter_menu .o-dropdown-item, .o_filter_menu .dropdown-item").getByText("Installed").first();
  if (await item.count()) { await item.click(); actions++; }
  await page.waitForTimeout(1500);
}
const cards = await page.evaluate(() => [...document.querySelectorAll(".o_kanban_record .o_kanban_record_title, .oe_module_name, .o_kanban_record h4")].map(e => e.textContent.trim()).filter(Boolean));
log("apps cards shown", cards.length, JSON.stringify(cards.slice(0, 30)));
log("facets now", JSON.stringify(await page.evaluate(() => [...document.querySelectorAll(".o_searchview_facet")].map(f => f.textContent.trim()))));
log("task A actions (clicks)", actions, "seconds", (Date.now() - t0) / 1000);
await page.screenshot({ path: `${SHOTS}/ref-apps-installed.jpg`, type: "jpeg", quality: 60 });
// Task C: use against plan: Settings shows active users
await page.goto("http://localhost:8069/odoo/settings"); await page.waitForTimeout(3000);
const usersText = await page.evaluate(() => (document.querySelector("#invite_users, [name='active_user_count'], .o_setting_container")?.innerText ?? document.body.innerText).match(/\d[\d,]*\s+Active User[s]?/i)?.[0] ?? null);
log("settings active users", usersText);
await page.screenshot({ path: `${SHOTS}/ref-settings-users.jpg`, type: "jpeg", quality: 60 });
await browser.close();
