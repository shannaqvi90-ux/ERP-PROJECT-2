import type { Delivery, Token, TokenRow, Webhook, WebhookEvent } from "./types";

/** Records the integrations screens' tests show. */
export const tokenRow = (): TokenRow => ({
  id: "t1", tokenName: "Warehouse sync", tokenHint: "a1B2", state: "active", expiresAt: "2026-12-30T08:00:00Z", revokedAt: null, permissionCount: 2,
  createdAt: "2026-10-01T08:00:00Z", version: 1, canRevoke: false,
});

export const token = (): Token => ({
  id: "t1", tokenName: "Warehouse sync", tokenHint: "a1B2", state: "active", expiresAt: "2026-12-30T08:00:00Z", revokedAt: null, userId: "u1", userName: "Mariam Al Mansoori",
  permissions: ["contacts.contacts.read", "currency.rates.read"], createdAt: "2026-10-01T08:00:00Z", version: 1, canRevoke: false,
});

export const webhook = (): Webhook => ({
  id: "w1", webhookName: "Warehouse system", url: "https://hooks.example.com/erp", events: ["contacts.contact.created"], isActive: true, secretVersion: 1,
  createdAt: "2026-10-01T08:00:00Z", updatedAt: "2026-10-01T08:00:00Z", version: 1, canUpdate: false, canDelete: false,
});

export const webhookRow = () => ({
  id: "w1", webhookName: "Warehouse system", webhookUrl: "https://hooks.example.com/erp", eventCount: 1, isActive: true, createdAt: "2026-10-01T08:00:00Z", version: 1, canUpdate: false,
});

export const events = (): WebhookEvent[] => [
  { key: "contacts.contact.created", label: "A contact was created", readPermission: "contacts.contacts.read", recordType: "contacts.contact", recordRoute: "/api/contacts/contacts/{id}", canSubscribe: true },
  { key: "currency.rate.created", label: "An exchange rate was added", readPermission: "currency.rates.read", recordType: "currency.rate", recordRoute: "/api/currency/rates/{id}", canSubscribe: false },
];

export const deliveryRow = () => ({
  id: "d1", eventType: "contacts.contact.created", eventLabel: "A contact was created", subscriptionId: "w1", subscriptionName: "Warehouse system", deliveryStatus: "failed",
  tryCount: 8, responseCode: 503, deliveredAt: null, recordType: "contacts.contact", createdAt: "2026-10-02T08:00:00Z", replayOf: null, canReplay: false,
});

export const delivery = (): Delivery => ({
  id: "d1", eventId: "e1", eventType: "contacts.contact.created", eventLabel: "A contact was created", subscriptionId: "w1", subscriptionName: "Warehouse system", deliveryStatus: "failed",
  tryCount: 2, responseCode: 503, lastError: "http503", nextAttemptAt: null, deliveredAt: null, recordType: "contacts.contact", recordId: "c1",
  payload: { id: "e1", type: "contacts.contact.created", record: { type: "contacts.contact", id: "c1", href: "/api/contacts/contacts/c1" } },
  attempts: [
    { number: 1, startedAt: "2026-10-02T08:00:00Z", durationMs: 120, statusCode: 503, error: null, responseExcerpt: "maintenance" },
    { number: 2, startedAt: "2026-10-02T08:01:00Z", durationMs: 90, statusCode: null, error: "timeout", responseExcerpt: "" },
  ],
  createdAt: "2026-10-02T08:00:00Z", replayOf: null, canReplay: false,
});

/** A small OpenAPI document of the shape the generated one has. */
export const openApi = () => ({
  info: { title: "ERP platform API", description: "x" },
  paths: {
    "/api/contacts/contacts": {
      get: {
        operationId: "contacts.contacts.list", summary: "The workspace's contacts, a page at a time.", tags: ["contacts"], "x-erp-permission": "contacts.contacts.read",
        parameters: [{ name: "search", in: "query", description: "Words to look for." }],
        responses: { "200": { description: "OK", content: { "application/json": { example: { items: [], total: 0 } } } }, "401": { description: "Not signed in." }, "403": { description: "Not allowed." } },
      },
      post: {
        operationId: "contacts.contacts.create", summary: "Create a contact.", tags: ["contacts"], "x-erp-permission": "contacts.contacts.create",
        requestBody: { content: { "application/json": { example: { kind: "organisation", nameEn: "Al Noor Trading LLC" } } } },
        responses: { "201": { description: "Created", content: { "application/json": { example: { id: "0190a000-0000-7000-8000-0000000000c1" } } } }, "400": { description: "Not valid." } },
      },
    },
    "/api/contacts/contacts/{id}": {
      get: {
        operationId: "contacts.contacts.get", summary: "One contact.", tags: ["contacts"], "x-erp-permission": "contacts.contacts.read",
        parameters: [{ name: "id", in: "path", required: true, description: "The record's id (a GUID)." }],
        responses: { "200": { description: "OK" }, "404": { description: "Not found." } },
      },
    },
    "/api/health": { get: { operationId: "platform.health", summary: "Liveness and database connectivity.", tags: ["platform"], "x-erp-anonymous": "Container health checks.", responses: { "200": { description: "OK" } } } },
  },
});
