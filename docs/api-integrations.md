# Using the API from another system

Everything a screen does is a documented call. The description is served at `/api/openapi/v1.json` (OpenAPI 3.1) and
read in the app under Settings, API reference (G then P). Each operation names the permission it needs, its parameters, an
example request and answer, and every error it can give (an RFC 9457 problem document with a stable `code`).

## Signing in with an API token

1. Open Settings, API tokens (G then T), press Alt+N, name the token, choose how long it works and which permissions it
   holds (never more than your own), and make it. The secret is shown once: copy it.
2. Send it as `Authorization: Bearer <secret>`. No cookie and no `X-Erp-Request` header are needed.
3. The token holds only the permissions it was made with, and only while its maker still holds them. A token cannot make
   another token. Revoke it from its form: it stops working at once. A token also ends when its maker's password is
   changed or reset, they are signed out everywhere, or they are deactivated.

```
curl -H 'Authorization: Bearer <secret>' 'https://erp.example/api/contacts/contacts?take=10&search=noor'
```

## Webhooks

Register an https address under Settings, Webhooks (G then I): a name, the address and the events it wants. Addresses
that reach private, loopback or link-local networks are refused, when registered and again on every delivery. The
signing secret is shown once (and again whenever you rotate it).

An event carries no business data: its id, kind, moment, workspace, who did it, and the record's type, id and route.
Read the record with your token.

```json
{ "id": "…", "type": "contacts.contact.created", "occurredAt": "2026-12-01T09:30:00+04:00", "workspaceId": "…", "actorId": "…",
  "record": { "type": "contacts.contact", "id": "…", "href": "/api/contacts/contacts/…" } }
```

Headers: `X-Erp-Event`, `X-Erp-Delivery`, `X-Erp-Timestamp` (seconds since 1970) and `X-Erp-Signature: v1=<hex>`, the
HMAC-SHA256 of `<timestamp>.<body>` with the secret. Check the signature, refuse a timestamp more than five minutes old,
answer 2xx within ten seconds. Anything else is tried again after 1 minute, 5 minutes, 30 minutes, 2, 6, 12 and 24
hours (eight tries); every try, with the answer received, is in Webhook deliveries (G then D), where a finished delivery
can be sent again.

## For operators

Set `ERP_INTEGRATIONS_SIGNING_KEY` to a long random value for the web app and the worker (the demo default is for the demo
only): webhook secrets are made from it and never stored, so changing it changes every secret.
