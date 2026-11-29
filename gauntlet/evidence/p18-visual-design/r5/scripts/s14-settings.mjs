import { open, signIn, BASE, shot } from "./lib.mjs";
const { browser, page, errors } = await open({ colorScheme: "light" });
await signIn(page, "admin.ar@alnoor.example");
await page.goto(BASE + "/numbering/sequences"); await page.waitForTimeout(2500);
await page.evaluate(() => { document.documentElement.dataset.theme = "light"; });
await shot(page, "12-ar-settings-sequences-light");
console.log(errors);
await browser.close();
