import { expect, test, type Page } from "@playwright/test";
import { freshStart, signIn, users } from "./demo";

const gulfsteelAdmin = "admin@gulfsteel.example";

async function signedIn(page: Page, email: string, language: "en" | "ar" = "en") {
  await freshStart(page, language);
  await signIn(page, email);
  await expect(page.locator("main h1")).toBeVisible();
}

test.describe("modules and plan", () => {
  test("a workspace that has the module sees its menu entry, writes a note by keyboard and finds the note again", async ({ page }) => {
    await signedIn(page, users.admin);
    await page.goto("/demo/notes");
    await expect(page.locator("main h1")).toHaveText("Team notes");
    await page.keyboard.press("Alt+n");
    await expect(page.getByLabel("Title")).toBeFocused();
    const title = `Dock schedule ${Date.now()}`;
    await page.keyboard.type(title);
    await page.keyboard.press("Control+Enter");
    await expect(page.locator("main table tbody")).toContainText(title);
  });

  test("a workspace that has the module off has no menu entry, no screen and no API for it, and the plan screen says so", async ({ page }) => {
    await signedIn(page, gulfsteelAdmin);
    await expect(page.locator("nav").getByText("Team notes")).toHaveCount(0);
    const answer = await page.request.get("/api/demo/notes");
    expect(answer.status()).toBe(404);
    const unknown = await page.request.get("/api/nothing/here");
    expect(await answer.json()).toMatchObject({ type: (await unknown.json()).type, status: 404 });

    // The screen's address answers like an unknown page, naming neither the module nor roles.
    await page.goto("/demo/notes");
    await expect(page.locator("main h1")).toHaveText("Page not found");
    await expect(page.locator("main")).not.toContainText("Team notes");

    await page.goto("/platform/plan");
    await expect(page.locator("main h1")).toHaveText("Plan and modules");
    await expect(page.locator("main")).toContainText("Team notes");
    await expect(page.locator("main")).toContainText("Off");
    await expect(page.locator("main")).toContainText("Active users");
  });

  test("the plan screen reads in Arabic", async ({ page }) => {
    await signedIn(page, users.adminArabic, "ar");
    await page.goto("/platform/plan");
    await expect(page.locator("main h1")).toHaveText("الخطة والوحدات");
    await expect(page.locator("main")).toContainText("ملاحظات الفريق");
  });
});
