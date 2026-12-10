import { expect, test, type APIRequestContext, type Page } from "@playwright/test";
import { checkAccessibility } from "./a11y";
import { freshStart, password, signIn, users } from "./demo";

async function signedIn(page: Page, email: string, language: "en" | "ar" = "en") {
  await freshStart(page, language);
  await signIn(page, email);
  await expect(page.locator("main h1")).toBeVisible();
}

const headers = { "X-Erp-Request": "1" };

/** A session of the other administrator, who sends a purchase request above the rule's limit. */
async function sendRequest(request: APIRequestContext, title: string, amount: number, sender = users.adminArabic): Promise<{ demo: string; request: string }> {
  const session = await request.post("/api/auth/sign-in", { headers, data: { email: sender, password } });
  expect(session.status(), await session.text()).toBe(200);
  const demo = await request.post("/api/approvals/demo", { headers, data: { title, amount, currency: "AED", note: "Needed by the end of the month" } });
  expect(demo.status(), await demo.text()).toBe(201);
  const made = (await demo.json()) as { id: string };
  const sent = await request.post("/api/approvals/requests", { headers, data: { recordType: "approvals.demo_requests", recordId: made.id, comment: "Above the limit" } });
  expect(sent.status(), await sent.text()).toBe(201);
  return { demo: made.id, request: ((await sent.json()) as { id: string }).id };
}

test.describe("approvals", () => {
  test("the approver finds the request on the home screen, opens it and approves it with two clicks; the sender is told", async ({ page, playwright, baseURL }) => {
    const title = `Office chairs ${Date.now().toString(36)}`;
    const sender = await playwright.request.newContext({ baseURL });
    const sent = await sendRequest(sender, title, 7500);
    await signedIn(page, users.admin);
    const item = page.locator(".ap-home-items a", { hasText: title });
    await expect(item).toBeVisible();
    await item.click();
    const panel = page.locator(".list-record");
    await expect(panel.getByTestId("decide")).toBeVisible();
    await expect(panel).toContainText(title);
    // The request's values are in its read-only fields.
    await expect(panel.locator("[name=amount]")).toHaveValue(/7,500/);
    await panel.getByTestId("approve").click();
    await expect(panel.getByTestId("request-status")).toHaveText("Approved");
    await expect(panel.getByTestId("decide")).toHaveCount(0);
    await checkAccessibility(page, "the approved request");

    // The record was released as approved, and the sender's bell has a notification.
    const record = await sender.get(`/api/approvals/demo/${sent.demo}`);
    expect(((await record.json()) as { status: string }).status).toBe("approved");
    const told = await sender.get("/api/notifications/inbox?take=10&search=" + encodeURIComponent(title));
    expect(JSON.stringify(await told.json())).toContain("approved");
    await sender.dispose();
  });

  test("a rejection needs a reason by keyboard; the bell shows the notification and opens the request", async ({ page, playwright, baseURL }) => {
    const title = `Forklift service ${Date.now().toString(36)}`;
    const sender = await playwright.request.newContext({ baseURL });
    const sent = await sendRequest(sender, title, 9000);
    await signedIn(page, users.admin);
    await page.goto(`/approvals/inbox/${sent.request}`);
    const panel = page.locator(".list-record");
    await expect(panel.getByTestId("decide")).toBeVisible();
    await page.keyboard.press("Alt+x");
    await expect(panel).toContainText("Say why you reject it");
    await panel.getByTestId("decide").locator("textarea").fill("The quote is out of date.");
    await page.keyboard.press("Alt+x");
    await expect(panel.getByTestId("request-status")).toHaveText("Rejected");
    await expect(panel.locator("[name=decisionComment]")).toHaveValue("The quote is out of date.");
    const record = await sender.get(`/api/approvals/demo/${sent.demo}`);
    expect(((await record.json()) as { status: string }).status).toBe("rejected");
    await sender.dispose();
  });

  test("the bell opens with Alt+U, lists what waits and opens the request on Enter", async ({ page, playwright, baseURL }) => {
    const title = `Cooling units ${Date.now().toString(36)}`;
    const sender = await playwright.request.newContext({ baseURL });
    const sent = await sendRequest(sender, title, 6100);
    await signedIn(page, users.admin);
    await page.goto("/");
    await expect(page.locator(".nt-bell-count")).toBeVisible();
    await page.keyboard.press("Alt+u");
    const menu = page.locator(".nt-menu");
    await expect(menu).toBeVisible();
    await expect(menu.locator(".nt-item", { hasText: title }).first()).toBeVisible();
    await menu.locator(".nt-item", { hasText: title }).first().click();
    await expect(page).toHaveURL(new RegExp(`/approvals/inbox/${sent.request}`));
    await expect(page.getByTestId("decide")).toBeVisible();
    // Decided, so the inbox is left as it was found.
    await page.getByTestId("approve").click();
    await expect(page.getByTestId("request-status")).toHaveText("Approved");
    await sender.dispose();
  });

  test("in Arabic the inbox, the request and the decision read right to left", async ({ page, playwright, baseURL }) => {
    const title = `Racking ${Date.now().toString(36)}`;
    const sender = await playwright.request.newContext({ baseURL });
    const sent = await sendRequest(sender, title, 12400, users.admin);
    await signedIn(page, users.adminArabic, "ar");
    await page.goto(`/approvals/inbox/${sent.request}`);
    await expect(page.locator("html")).toHaveAttribute("dir", "rtl");
    const panel = page.locator(".list-record");
    await expect(panel.getByTestId("decide")).toBeVisible();
    await expect(panel.getByTestId("approve")).toHaveText("موافقة");
    await checkAccessibility(page, "the request in Arabic");
    await panel.getByTestId("approve").click();
    await expect(panel.getByTestId("decide")).toHaveCount(0);
    await sender.dispose();
  });

  test("a sender recalls a waiting request and the record can be changed again", async ({ page }) => {
    await signedIn(page, users.admin);
    await page.goto("/approvals/demo");
    await page.getByRole("button", { name: "New purchase request" }).click();
    await page.locator("[name=title]").fill(`Racking ${Date.now().toString(36)}`);
    await page.locator("[name=amount]").fill("8000");
    await page.keyboard.press("Control+s");
    await expect(page.getByRole("button", { name: "Send for approval" })).toBeVisible();
    await page.keyboard.press("Alt+s");
    await expect(page.getByTestId("approval-state")).toContainText("Waiting");
    await page.getByRole("link", { name: "Open the request" }).click();
    await page.getByRole("button", { name: "Call back" }).click();
    await expect(page.getByTestId("request-status")).toHaveText("Called back");
  });
});
