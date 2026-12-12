// Informal, read-only: on the shared reference rig, find out which modules (apps) the company has. Nothing is installed or changed.
import { chromium } from "/home/shan/critic/p17-module-switching-r4/gauntlet/compare/node_modules/playwright-core/index.mjs";
const OUT = "/home/shan/evidence-staging/p17-module-switching/r4/browser";
const browser = await chromium.launch({ executablePath: process.env.HOME + "/.cache/ms-playwright/chromium-1243/chrome-linux64/chrome" });
const p = await (await browser.newContext({ viewport: { width: 1440, height: 900 } })).newPage();
await p.goto("http://localhost:8069/web/login"); await p.fill("#login", "admin"); await p.fill("#password", "admin"); await p.press("#password", "Enter");
await p.waitForTimeout(4000);
const t0 = Date.now();
await p.goto("http://localhost:8069/odoo/apps"); await p.waitForTimeout(4000);
const facets = await p.locator(".o_searchview_facet").allInnerTexts();
console.log("default facets:", JSON.stringify(facets));
// remove the default facet and choose Installed from the filter menu
await p.locator(".o_searchview_facet .o_facet_remove").first().click().catch(() => {});
await p.locator(".o_searchview_dropdown_toggler").click(); await p.waitForTimeout(500);
await p.getByText("Installed", { exact: true }).first().click(); await p.waitForTimeout(1500);
console.log("facets after:", JSON.stringify(await p.locator(".o_searchview_facet").allInnerTexts()));
const cards = await p.locator(".o_kanban_record:not(.o_kanban_ghost) .o_kanban_record_title, .o_kanban_record:not(.o_kanban_ghost) h4").allInnerTexts();
console.log("installed count:", cards.length, JSON.stringify(cards.slice(0, 30)));
console.log("seconds:", (Date.now() - t0) / 1000, "clicks: open Apps 1, remove facet 1, filter menu 1, Installed 1 = 4");
await p.screenshot({ path: `${OUT}/ref-installed-modules.jpg`, type: "jpeg", quality: 60 });
await browser.close();
