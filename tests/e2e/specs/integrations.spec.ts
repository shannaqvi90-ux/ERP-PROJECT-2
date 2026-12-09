import { expect, test, type Page } from "@playwright/test";
import { checkAccessibility } from "./a11y";
import { freshStart, signIn, users } from "./demo";

async function signedIn(page: Page, email: string, language: "en" | "ar" = "en") {
  await freshStart(page, language);
  await signIn(page, email);
  await expect(page.locator("main h1")).toBeVisible();
}

test.describe("integrations: API tokens, the API reference and webhooks", () => {
  test("an administrator makes a token by keyboard, uses it as a bearer, and revoking it stops it at once", async ({ page, playwright, baseURL }) => {
    await signedIn(page, users.admin);
    await page.locator("main").focus();
    await page.keyboard.press("g");
    await page.keyboard.press("t");
    await expect(page).toHaveURL(/\/integrations\/tokens$/);
    await expect(page.locator("main h1")).toHaveText("API tokens");
    await expect(page.locator("table[role=grid] tbody tr").first()).toBeVisible();

    await page.keyboard.press("Alt+n");
    const form = page.locator(".list-record");
    const name = `E2E reader ${Date.now()}`;
    await form.locator('input[name="tokenName"]').fill(name);
    await form.getByRole("checkbox", { name: "View contacts" }).check();
    await page.keyboard.press("Control+Enter");

    const secret = (await page.getByTestId("token-secret").textContent())!.trim();
    expect(secret).toMatch(/^[A-Za-z0-9_-]{43}$/);

    // No cookie, only the bearer: what the token holds works, the rest does not.
    const api = await playwright.request.newContext({ baseURL, extraHTTPHeaders: { Authorization: `Bearer ${secret}` } });
    expect((await api.get("/api/contacts/contacts?take=1")).status()).toBe(200);
    expect((await api.get("/api/identity/users?take=1")).status()).toBe(403);

    // Revoke it from its form.
    await page.getByRole("button", { name: "Done" }).click();
    await page.getByRole("searchbox").fill(name);
    await page.locator("table[role=grid] tbody tr", { hasText: name }).first().click();
    await page.locator(".list-record").getByRole("button", { name: "Revoke" }).click();
    await expect(page.locator(".list-record .ig-badge").first()).toHaveText("Revoked");
    expect((await api.get("/api/contacts/contacts?take=1")).status()).toBe(401);
    await api.dispose();
    await checkAccessibility(page);
  });

  test("the API reference is searched and walked by keyboard and shows an example and a curl line", async ({ page }) => {
    await signedIn(page, users.admin);
    await page.locator("main").focus();
    await page.keyboard.press("g");
    await page.keyboard.press("p");
    await expect(page).toHaveURL(/\/integrations\/api$/);
    await expect(page.locator("main h1")).toHaveText("API reference");
    await page.keyboard.press("/");
    await expect(page.getByRole("searchbox")).toBeFocused();
    await page.keyboard.type("integrations.webhooks.create");
    await expect(page.locator(".ig-op")).toHaveCount(1);
    await page.keyboard.press("ArrowDown");
    const detail = page.locator(".ig-api-detail");
    await expect(detail).toContainText("Needs the permission integrations.webhooks.create.");
    await expect(detail).toContainText("curl -X POST");
    await expect(detail).toContainText('"webhookName"');
    await expect(detail).toContainText("403");
    await checkAccessibility(page);
  });

  test("a webhook is registered, tested, and its delivery and every try show in the log; a private address is refused", async ({ page }) => {
    await signedIn(page, users.admin);
    await page.goto("/integrations/webhooks");
    // Alt+N is bound once the screen knows the user may register a webhook (its New button shows).
    await expect(page.locator("main h1")).toHaveText("Webhooks");
    await expect(page.locator('main button[aria-keyshortcuts="Alt+N"]')).toBeVisible();
    await page.keyboard.press("Alt+n");
    const form = page.locator(".list-record");
    const name = `E2E hook ${Date.now()}`;
    await form.locator('input[name="webhookName"]').fill(name);

    // The address must be public: an inner one is refused with the reason.
    await form.locator('input[name="url"]').fill("https://169.254.169.254/latest/meta-data");
    await form.getByRole("checkbox", { name: /Test event/ }).check();
    await page.keyboard.press("Control+Enter");
    await expect(form.getByText(/private, local or internal network/)).toBeVisible();

    await form.locator('input[name="url"]').fill("https://hooks.example.com/erp");
    await page.keyboard.press("Control+Enter");
    const secret = (await page.getByTestId("webhook-secret").textContent())!.trim();
    expect(secret).toMatch(/^whsec_[A-Za-z0-9_-]{43}$/);

    // A test event goes out (to a name nobody serves here: the log shows the try and why it failed, then the wait).
    await page.locator(".list-record").getByRole("button", { name: "Send a test" }).click();
    await expect(page.getByText("A test event is on its way")).toBeVisible();
    await page.locator(".list-record").getByRole("button", { name: "Deliveries" }).click();
    await expect(page).toHaveURL(/\/integrations\/deliveries/);
    const row = page.locator("table[role=grid] tbody tr", { hasText: "Test event" }).first();
    await expect(row).toBeVisible({ timeout: 30_000 });
    await expect.poll(async () => (await page.request.get("/api/integrations/deliveries?take=5&filter=" + encodeURIComponent("eventType eq 'integrations.webhook.ping'"))).json().then((j) => j.items?.[0]?.tryCount ?? 0), { timeout: 60_000 }).toBeGreaterThanOrEqual(1);
    await checkAccessibility(page);
  });

  test("a reader sees the screens and none of the buttons that change anything", async ({ page }) => {
    await signedIn(page, users.viewer);
    for (const [path, heading, button] of [
      ["/integrations/tokens", "API tokens", "New API token"],
      ["/integrations/webhooks", "Webhooks", "New webhook"],
    ] as const) {
      await page.goto(path);
      await expect(page.locator("main h1")).toHaveText(heading);
      await expect(page.getByRole("button", { name: button })).toHaveCount(0);
    }
  });

  test("the screens and the reference speak Arabic, right to left", async ({ page }) => {
    await signedIn(page, users.adminArabic, "ar");
    await page.goto("/integrations/api");
    await expect(page.locator("main h1")).toHaveText("مرجع الواجهة البرمجية");
    await expect(page.locator("html")).toHaveAttribute("dir", "rtl");
    await page.goto("/integrations/webhooks");
    await expect(page.locator("main h1")).toHaveText("خطافات الويب");
    await page.goto("/integrations/tokens");
    await expect(page.locator("main h1")).toHaveText("رموز الواجهة البرمجية");
  });
});
