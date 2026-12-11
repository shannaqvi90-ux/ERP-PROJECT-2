import { expect, test } from "@playwright/test";
import { password } from "./demo";

/** The platform operator console (p17): its own process and port (./erp starts it beside the app, ERP_OPERATOR_URL in verify). */
const consoleUrl = process.env.ERP_OPERATOR_URL ?? "http://localhost:8082";
const operator = "operator@platform.example";

async function signInToConsole(page: import("@playwright/test").Page) {
  await page.goto(`${consoleUrl}/`);
  await expect(page.getByLabel("E-mail address")).toBeFocused();
  await page.keyboard.type(operator);
  await page.keyboard.press("Tab");
  await page.keyboard.type(password);
  await page.keyboard.press("Enter");
  await expect(page.locator("main h1")).toHaveText("Workspaces");
}

test.describe("platform operator console", () => {
  test("an operator signs in by keyboard, filters to a workspace and opens its plan, modules and use", async ({ page }) => {
    await signInToConsole(page);
    await expect(page.locator("main table")).toContainText("alnoor");
    await expect(page.locator("main table")).toContainText("gulfsteel");
    await page.keyboard.press("/");
    await page.keyboard.type("gulf");
    await expect(page.locator("main table tbody tr")).toHaveCount(1);
    await page.keyboard.press("ArrowDown");
    await page.keyboard.press("Enter");
    const panel = page.getByRole("dialog");
    await expect(panel).toContainText("Gulf Steel");
    await expect(panel).toContainText("Team notes");
    await expect(panel).toContainText("Off");
    await expect(panel).toContainText("Active users");
    await expect(panel).toContainText("Core, no limits");
    await page.keyboard.press("Escape");
    await expect(panel).toHaveCount(0);
  });

  test("closing a workspace without the owner's retention period is refused with a clear message and changes nothing", async ({ page }) => {
    await signInToConsole(page);
    await page.getByRole("button", { name: "gulfsteel" }).click();
    const panel = page.getByRole("dialog");
    await panel.getByRole("button", { name: "Close workspace" }).click();
    await expect(panel.getByLabel("Keep the data for (days)")).toBeFocused();
    await page.keyboard.press("Enter");
    await expect(panel.getByRole("alert")).toContainText("The retention period is not set");
    await expect(panel).toContainText("Active");
  });

  test("the console reads in Arabic, and the workspaces' application serves none of it", async ({ page, baseURL }) => {
    await signInToConsole(page);
    await page.keyboard.press("Alt+l");
    await expect(page.locator("html")).toHaveAttribute("dir", "rtl");
    await expect(page.locator("main h1")).toHaveText("مساحات العمل");
    await expect(page.locator("main table")).toContainText("الخليج لتصنيع الصلب");

    const onApp = await page.request.get(`${baseURL}/api/operator/workspaces`);
    expect(onApp.status()).toBe(404);
    // The console's page is not in the application's web root at all.
    const page2 = await page.request.get(`${baseURL}/operator.html`);
    expect(page2.status()).not.toBe(200);
    expect(await page2.text()).not.toContain("operator");
  });
});
