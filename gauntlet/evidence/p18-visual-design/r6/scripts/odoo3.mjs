import { open, OUT } from "./lib.mjs";
const { browser, page, errors } = await open({ colorScheme: "light" });
await page.goto("http://localhost:8069/web/login");
await page.fill("input[name=login]", process.argv[2] ?? "admin"); await page.fill("input[name=password]", process.argv[2] ?? "admin");
await page.click("button[type=submit]"); await page.waitForTimeout(3000);
for (const a of ["base.action_res_users", "base.action_res_company_form", "base.ir_sequence_form", "base.action_currency_form", "base.action_res_groups"]) {
  await page.goto(`http://localhost:8069/odoo/action-${a}?debug=1`); await page.waitForTimeout(5000);
  const r = await page.evaluate(() => {
    const cells = [...document.querySelectorAll("td.o_data_cell, td")];
    const cut = cells.filter(c => c.scrollWidth > c.clientWidth + 1 && c.innerText.trim());
    return { url: location.pathname, cells: cells.length, cut: cut.length, titled: cut.filter(c => c.title).length, sample: cut.slice(0, 4).map(c => c.innerText.slice(0, 30)), headers: [...document.querySelectorAll("th")].map(h => h.innerText.trim()).filter(Boolean).join("|") };
  });
  console.log(a, JSON.stringify(r));
  if (a.includes("sequence")) { await page.addStyleTag({ content: ".o_main_navbar .o_menu_brand, .o_navbar_apps_menu, img[src*=logo]{visibility:hidden!important}" }); await page.screenshot({ path: `${OUT}/odoo-sequences-${process.argv[2] ?? "admin"}.jpg`, type: "jpeg", quality: 70 }); }
}
console.log(errors); await browser.close();
