import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { mockFetch, render, type Rendered } from "../../test/render";
import { type Call, settleUntilQuiet, sweepKeys, sweepTimeLimit } from "../../test/keySweep";
import { App } from "../shell/App";
import { delivery, deliveryRow, events, openApi, token, tokenRow, webhook, webhookRow } from "./testing";

// G2 on screen for the integrations screens, by keyboard: the whole app is shown to a user who may read
// tokens, webhooks and deliveries and change nothing; on each screen, with a record open and on the list alone,
// every key a keyboard has is pressed alone and with every modifier, and every control the keyboard reaches is
// activated: no request other than a read leaves (the user's own list views excepted), and no key makes a
// token, registers a webhook, rotates a secret, sends a test, removes a webhook or replays a delivery.

let view: Rendered | undefined;
let calls: Call[] = [];

beforeEach(() => localStorage.clear());
afterEach(() => closeView());

function closeView() {
  view?.unmount();
  view = undefined;
}

const reads = ["integrations.tokens.read", "integrations.webhooks.read", "integrations.deliveries.read"];

const session = (permissions: string[]) => ({
  authenticated: true,
  user: { id: "u1", email: "viewer@alnoor.example", displayName: "Huda Viewer", language: "en" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور للتجارة ذ.م.م" },
  permissions,
  menu: [
    { key: "integrations.tokens", labelKey: "integrations.menu.tokens", path: "/integrations/tokens", group: "settings" },
    { key: "integrations.webhooks", labelKey: "integrations.menu.webhooks", path: "/integrations/webhooks", group: "settings" },
    { key: "integrations.deliveries", labelKey: "integrations.menu.deliveries", path: "/integrations/deliveries", group: "settings" },
    { key: "integrations.api", labelKey: "integrations.menu.api", path: "/integrations/api", group: "settings" },
  ],
  expiresAt: null,
});

const column = (key: string, labelKey: string, type = "text") => ({
  key, labelKey, type, sortable: true, filterable: true, groupable: false, aggregate: false, hidden: false, choices: [], operators: ["eq", "contains"],
});
const definition = (key: string, endpoint: string, first: string, labelKey: string) => ({
  key, labelKey: `${key}.title`, endpoint, columns: [column(first, labelKey)], searchFields: [first], defaultSort: first, presets: [], canShare: false, maxTake: 200,
});

async function open(path: string, permissions: string[]): Promise<Call[]> {
  closeView();
  window.history.replaceState(null, "", path);
  calls = mockFetch((method, url) => {
    const p = new URL(url, "http://localhost").pathname;
    if (url === "/api/auth/session") return { status: 200, body: session(permissions) };
    if (method !== "GET") return { status: 403, body: { code: "forbidden", title: "Not allowed." } };
    if (p === "/api/lists/integrations.tokens/definition") return { status: 200, body: definition("integrations.tokens", "/api/integrations/tokens", "tokenName", "integrations.token.name") };
    if (p === "/api/lists/integrations.webhooks/definition") return { status: 200, body: definition("integrations.webhooks", "/api/integrations/webhooks", "webhookName", "integrations.webhook.name") };
    if (p === "/api/lists/integrations.deliveries/definition") return { status: 200, body: definition("integrations.deliveries", "/api/integrations/deliveries", "eventType", "integrations.delivery.event") };
    if (p.endsWith("/views")) return { status: 200, body: { items: [] } };
    if (p === "/api/integrations/tokens") return { status: 200, body: { items: [tokenRow()], total: 1, next: null } };
    if (p === "/api/integrations/tokens/t1") return { status: 200, body: token() };
    if (p === "/api/integrations/tokens/permissions") return { status: 200, body: [] };
    if (p === "/api/integrations/webhooks") return { status: 200, body: { items: [webhookRow()], total: 1, next: null } };
    if (p === "/api/integrations/webhooks/w1") return { status: 200, body: webhook() };
    if (p === "/api/integrations/webhooks/events") return { status: 200, body: events() };
    if (p === "/api/integrations/deliveries") return { status: 200, body: { items: [deliveryRow()], total: 1, next: null } };
    if (p === "/api/integrations/deliveries/d1") return { status: 200, body: delivery() };
    if (p === "/api/openapi/v1.json") return { status: 200, body: openApi() };
    return { status: 404, body: {} };
  });
  view = await render(<App language="en" />);
  await settleUntilQuiet(() => calls, () => view?.container.querySelector("main h1, main h2, main [role=grid]") != null);
  return calls;
}

const here = () => window.location.pathname + window.location.search;

async function sweep(path: string) {
  await open(path, reads);
  expect(view!.container.querySelector("main"), `${path} shows its screen`).not.toBeNull();
  return sweepKeys({
    exhaustive: false,
    calls,
    shown: () => here() === path && view?.container.querySelector("main") !== null,
    reopen: () => open(path, reads),
    targets: [() => view!.container.querySelector<HTMLElement>("main h2[tabindex], main h1, main [role=grid], main table") ?? null],
    states: [],
    forbidden: () => (window.location.pathname.endsWith("/new") ? "a new record offered to a user who may not add one" : null),
  });
}

describe("integrations screens by keyboard, for a user who may read them and change nothing", () => {
  for (const path of [
    "/integrations/tokens?open=t1",
    "/integrations/webhooks?open=w1",
    "/integrations/deliveries?open=d1",
    "/integrations/tokens",
    "/integrations/webhooks",
    "/integrations/deliveries",
    "/integrations/api",
  ]) {
    it(`${path}: no key, and no control the keyboard reaches, sends anything but reads`, async () => {
      expect(await sweep(path)).toEqual([]);
    }, sweepTimeLimit);
  }
});
