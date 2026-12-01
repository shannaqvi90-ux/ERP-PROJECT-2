import { open, OUT } from "./lib.mjs";
const { browser, page, errors } = await open({ colorScheme: "light" });
await page.goto("http://localhost:8069/web/login");
await page.fill("input[name=login]", "admin"); await page.fill("input[name=password]", "admin");
await page.click("button[type=submit]");
await page.waitForTimeout(3000);
const shots = [["contacts?view_type=list", "odoo-list"], ["contacts", "odoo-kanban"]];
const res = {};
for (const [path, name] of shots) {
  await page.goto("http://localhost:8069/odoo/" + path);
  await page.waitForTimeout(5000);
  // hide branding
  await page.addStyleTag({ content: ".o_main_navbar .o_menu_brand, .o_navbar_apps_menu, img[src*=logo], .o_user_menu img{visibility:hidden!important}" });
  res[name] = await page.evaluate(() => {
    const cells = [...document.querySelectorAll("td")];
    const cut = cells.filter(c => c.scrollWidth > c.clientWidth + 1 && c.innerText.trim());
    return { cells: cells.length, cut: cut.length, titled: cut.filter(c => c.title).length, sample: cut.slice(0, 6).map(c => c.innerText.slice(0, 40)), resize: document.querySelectorAll(".o_resize").length, headers: [...document.querySelectorAll("th")].map(h => h.innerText.trim()).filter(Boolean) };
  });
  await page.screenshot({ path: `${OUT}/${name}.jpg`, type: "jpeg", quality: 70 });
}
console.log(JSON.stringify({ res, errors }, null, 1));
await browser.close();
