import { act } from "react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { mockFetch, render, setInput, type Rendered } from "../../test/render";
import { settleUntilQuiet, type Call } from "../../test/keySweep";
import { App } from "../shell/App";
import { curlOf } from "./ApiReferencePage";
import { delivery, deliveryRow, events, openApi, token, tokenRow, webhook, webhookRow } from "./testing";

let view: Rendered | undefined;
let calls: (Call & { body: unknown })[] = [];

beforeEach(() => localStorage.clear());
afterEach(() => {
  view?.unmount();
  view = undefined;
});

const all = [
  "integrations.tokens.read", "integrations.tokens.create", "integrations.tokens.revoke", "integrations.webhooks.read", "integrations.webhooks.create",
  "integrations.webhooks.update", "integrations.webhooks.delete", "integrations.deliveries.read", "integrations.deliveries.replay",
];

const session = (permissions: string[], language: string) => ({
  authenticated: true,
  user: { id: "u1", email: "admin@alnoor.example", displayName: "Mariam Al Mansoori", language, numerals: "latn" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م" },
  permissions,
  menu: [],
  expiresAt: null,
});

const column = (key: string, labelKey: string, type = "text") => ({ key, labelKey, type, sortable: true, filterable: true, groupable: false, aggregate: false, hidden: false, choices: [], operators: ["eq", "contains"] });
const list = (key: string, endpoint: string, first: string, labelKey: string) => ({
  key, labelKey: `${key}.title`, endpoint, columns: [column(first, labelKey)], searchFields: [first], defaultSort: first, presets: [], canShare: false, maxTake: 200,
});

type Reply = { status: number; body?: unknown };

async function open(path: string, permissions = all, override?: (method: string, path: string, body: unknown) => Reply | undefined, language: "en" | "ar" = "en") {
  view?.unmount();
  window.history.replaceState(null, "", path);
  calls = mockFetch((method, url, body) => {
    const p = new URL(url, "http://localhost").pathname;
    const custom = override?.(method, p, body);
    if (custom) return custom;
    if (url === "/api/auth/session") return { status: 200, body: session(permissions, language) };
    if (p === "/api/lists/integrations.tokens/definition") return { status: 200, body: list("integrations.tokens", "/api/integrations/tokens", "tokenName", "integrations.token.name") };
    if (p === "/api/lists/integrations.webhooks/definition") return { status: 200, body: list("integrations.webhooks", "/api/integrations/webhooks", "webhookName", "integrations.webhook.name") };
    if (p === "/api/lists/integrations.deliveries/definition") return { status: 200, body: list("integrations.deliveries", "/api/integrations/deliveries", "eventType", "integrations.delivery.event") };
    if (p.endsWith("/views")) return { status: 200, body: { items: [] } };
    if (p === "/api/integrations/tokens" && method === "GET") return { status: 200, body: { items: [tokenRow()], total: 1, next: null } };
    if (p === "/api/integrations/tokens/t1") return { status: 200, body: token() };
    if (p === "/api/integrations/tokens/permissions") {
      return { status: 200, body: [{ key: "contacts.contacts.read", module: "contacts", label: "View contacts", moduleLabel: "Contacts", resource: "contacts", action: "read", resourceLabel: "Contacts" }] };
    }
    if (p === "/api/integrations/tokens" && method === "POST") return { status: 201, body: { ...token(), id: "t2", tokenName: "New one", secret: "S3cretS3cretS3cretS3cretS3cretS3cretS3cr" } };
    if (p === "/api/integrations/webhooks" && method === "GET") return { status: 200, body: { items: [webhookRow()], total: 1, next: null } };
    if (p === "/api/integrations/webhooks/w1") return { status: 200, body: { ...webhook(), canUpdate: true, canDelete: true } };
    if (p === "/api/integrations/webhooks/events") return { status: 200, body: events() };
    if (p === "/api/integrations/webhooks/w1/ping") return { status: 200, body: { deliveryId: "d9" } };
    if (p === "/api/integrations/webhooks/w1/rotate-secret") return { status: 200, body: { ...webhook(), secretVersion: 2, secret: "whsec_newnewnewnewnewnewnewnewnewnewnewnewnewnew" } };
    if (p === "/api/integrations/deliveries" && method === "GET") return { status: 200, body: { items: [deliveryRow()], total: 1, next: null } };
    if (p === "/api/integrations/deliveries/d1") return { status: 200, body: { ...delivery(), canReplay: true } };
    if (p === "/api/integrations/deliveries/d1/replay") return { status: 200, body: { deliveryId: "d2" } };
    if (p === "/api/openapi/v1.json") return { status: 200, body: openApi() };
    return { status: 404, body: {} };
  }) as typeof calls;
  view = await render(<App language={language} />);
  await settleUntilQuiet(() => calls, () => view?.container.querySelector("main h1, main h2, main [role=grid]") != null);
}

const text = () => view!.container.textContent ?? "";
const buttonNamed = (name: string) => Array.from(view!.container.querySelectorAll<HTMLButtonElement | HTMLAnchorElement>("button, a.button")).find((b) => b.textContent?.trim() === name);

async function wait(ms = 50) {
  await act(async () => {
    await new Promise((r) => setTimeout(r, ms));
  });
}

describe("API tokens screen", () => {
  it("lists the tokens with their state and shows an open token's permissions, never a secret", async () => {
    await open("/integrations/tokens?open=t1");
    await wait();
    expect(text()).toContain("Warehouse sync");
    expect(text()).toContain("Working");
    expect(text()).toContain("contacts.contacts.read");
    expect(text()).not.toContain("Secret");
    // A working token has no revoke for a user who may not revoke (the fixture's canRevoke is false).
    expect(buttonNamed("Revoke")).toBeUndefined();
  });

  it("makes a token with chosen permissions and shows its secret once", async () => {
    await open("/integrations/tokens");
    await act(async () => buttonNamed("New API token")!.click());
    await wait();
    setInput(view!.container.querySelector<HTMLInputElement>('input[name="tokenName"]')!, "New one");
    await act(async () => view!.container.querySelector<HTMLInputElement>('.ig-check input[type="checkbox"]')!.click());
    await act(async () => {
      view!.container.querySelector<HTMLFormElement>(".record-form form, form")!.dispatchEvent(new Event("submit", { bubbles: true, cancelable: true }));
      await new Promise((r) => setTimeout(r, 0));
    });
    await settleUntilQuiet(() => calls);
    const post = calls.find((c) => c.method === "POST" && c.url === "/api/integrations/tokens");
    expect(post?.body).toMatchObject({ tokenName: "New one", permissions: ["contacts.contacts.read"], expiresInDays: 90 });
    expect(view!.container.querySelector("[data-testid=token-secret]")?.textContent).toBe("S3cretS3cretS3cretS3cretS3cretS3cretS3cr");
  });

  it("refuses a token with no permission before sending anything", async () => {
    await open("/integrations/tokens");
    await act(async () => buttonNamed("New API token")!.click());
    await wait();
    setInput(view!.container.querySelector<HTMLInputElement>('input[name="tokenName"]')!, "Nothing");
    await act(async () => {
      view!.container.querySelector<HTMLFormElement>("form")!.dispatchEvent(new Event("submit", { bubbles: true, cancelable: true }));
      await new Promise((r) => setTimeout(r, 0));
    });
    expect(calls.some((c) => c.method === "POST")).toBe(false);
    expect(text()).toContain("Choose at least one permission.");
  });

  it("offers a reader no new token", async () => {
    await open("/integrations/tokens", ["integrations.tokens.read"]);
    expect(buttonNamed("New API token")).toBeUndefined();
  });

  it("speaks Arabic", async () => {
    await open("/integrations/tokens?open=t1", all, undefined, "ar");
    await wait();
    expect(text()).toContain("يعمل");
    expect(text()).toContain("الصلاحيات");
  });
});

describe("webhooks screen", () => {
  it("shows the events by name, greys out the ones the user may not read and keeps the secret out of the form", async () => {
    await open("/integrations/webhooks?open=w1");
    await wait();
    expect(text()).toContain("A contact was created");
    const boxes = Array.from(view!.container.querySelectorAll<HTMLInputElement>('.ig-check input[type="checkbox"]'));
    expect(boxes.map((b) => [b.checked, b.disabled])).toEqual([[true, false], [false, true]]);
    expect(text()).not.toContain("whsec_");
  });

  it("sends a test event and says so, and shows a rotated secret once", async () => {
    await open("/integrations/webhooks?open=w1");
    await wait();
    await act(async () => {
      buttonNamed("Send a test")!.click();
      await new Promise((r) => setTimeout(r, 0));
    });
    await settleUntilQuiet(() => calls);
    expect(calls.some((c) => c.method === "POST" && c.url === "/api/integrations/webhooks/w1/ping")).toBe(true);
    expect(text()).toContain("A test event is on its way");
    await act(async () => {
      buttonNamed("New secret")!.click();
      await new Promise((r) => setTimeout(r, 0));
    });
    await settleUntilQuiet(() => calls);
    expect(view!.container.querySelector("[data-testid=webhook-secret]")?.textContent).toContain("whsec_");
  });

  it("asks before removing a webhook", async () => {
    await open("/integrations/webhooks?open=w1");
    await wait();
    await act(async () => buttonNamed("Remove")!.click());
    expect(calls.some((c) => c.method === "DELETE")).toBe(false);
    expect(text()).toContain("Remove this webhook and its delivery log?");
    await act(async () => {
      buttonNamed("Yes, remove")!.click();
      await new Promise((r) => setTimeout(r, 0));
    });
    await settleUntilQuiet(() => calls);
    expect(calls.some((c) => c.method === "DELETE" && c.url === "/api/integrations/webhooks/w1")).toBe(true);
  });
});

describe("webhook deliveries screen", () => {
  it("shows the JSON sent and every try with its answer, and sends a finished delivery again", async () => {
    await open("/integrations/deliveries?open=d1");
    await wait();
    expect(text()).toContain("maintenance");
    expect(text()).toContain("503");
    expect(text()).toContain("No answer in time");
    expect(view!.container.querySelector(".ig-code")?.textContent).toContain('"href": "/api/contacts/contacts/c1"');
    await act(async () => {
      buttonNamed("Send again")!.click();
      await new Promise((r) => setTimeout(r, 0));
    });
    await settleUntilQuiet(() => calls);
    expect(calls.some((c) => c.method === "POST" && c.url === "/api/integrations/deliveries/d1/replay")).toBe(true);
  });
});

describe("API reference", () => {
  it("groups the operations, searches by path, summary and permission, and shows the example and curl for the one chosen", async () => {
    await open("/integrations/api");
    await wait();
    expect(view!.container.querySelectorAll(".ig-op")).toHaveLength(4);
    setInput(view!.container.querySelector<HTMLInputElement>('input[type="search"]')!, "contacts.contacts.create");
    await wait();
    const ops = Array.from(view!.container.querySelectorAll<HTMLButtonElement>(".ig-op"));
    expect(ops).toHaveLength(1);
    await act(async () => ops[0]!.click());
    expect(text()).toContain("Needs the permission contacts.contacts.create.");
    expect(view!.container.querySelector(".ig-code")?.textContent).toContain('"nameEn": "Al Noor Trading LLC"');
    expect(text()).toContain("curl -X POST");
  });

  it("moves between operations with the arrow keys and tries a read with the user's own session", async () => {
    await open("/integrations/api");
    await wait();
    const search = view!.container.querySelector<HTMLInputElement>('input[type="search"]')!;
    setInput(search, "contacts");
    await wait();
    await act(async () => {
      search.dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowDown", bubbles: true, cancelable: true }));
    });
    expect(view!.container.querySelector(".ig-op.active")).not.toBeNull();
    await act(async () => buttonNamed("Try it with my session")!.click());
    await settleUntilQuiet(() => calls);
    expect(calls.some((c) => c.method === "GET" && c.url.startsWith("/api/contacts/contacts"))).toBe(true);
  });

  it("writes a curl line with the route's parameters named and the bearer header", () => {
    const entry = { id: "get /api/x/{id}", method: "GET", path: "/api/x/{id}", op: {}, tag: "x" };
    expect(curlOf(entry, "https://erp.example")).toBe("curl -X GET 'https://erp.example/api/x/<id>' \\\n  -H 'Authorization: Bearer <token>'");
    const post = { id: "post /api/x", method: "POST", path: "/api/x", op: { requestBody: { content: { "application/json": { example: { a: 1 } } } } }, tag: "x" };
    expect(curlOf(post, "https://erp.example")).toContain("-d '{\"a\":1}'");
  });
});
