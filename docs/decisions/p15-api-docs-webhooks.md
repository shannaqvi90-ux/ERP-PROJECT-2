# p15 — Webhooks: thin events, signed, retried by the job system, never to a private address

Date: 2026-12-01. Piece: p15-api-docs. Status: accepted (owner decision 2026-11-12, needs-human #44).

## Decision

- **Events.** A module registers the kinds of event it publishes with `services.AddWebhookEvent(...)`
  (`Erp.Modules.Integrations.Contracts`) and publishes with `IWebhookEvents.PublishAsync(kind, recordId)` inside its own unit
  of work (`serviceProvider.PublishWebhookAsync(...)` does nothing in a host without the module). Contacts publishes
  `contacts.contact.created|updated|archived|restored`, currency `currency.rate.created|updated|deleted`, integrations
  `integrations.webhook.ping`. An event carries **no business data**: its id, kind, moment, workspace, actor, and the record's
  type, id and route. The receiver reads the record through the API with its own token, so what it sees is decided by that
  token's permissions. A subscription may ask only for events whose records its maker may read (the event itself tells that
  such a record changed).
- **Subscriptions and deliveries** (`integrations.webhook_subscriptions`, `webhook_delivery_log`, `webhook_attempts`, all with
  `tenant_id`, forced row-level security, the audit trigger; attempts the application can only insert and read). Publishing inserts one delivery per active subscription that wants the event and queues one background job per
  delivery, in the same transaction: nothing is sent for a rolled-back request.
- **Signing.** `X-Erp-Signature: v1=<hex>` is HMAC-SHA256 over `<X-Erp-Timestamp>.<body>` with the subscription's secret. The
  secret is **not stored**: it is `whsec_` + HMAC(deployment key, workspace | subscription | version), shown when the
  subscription is made and when it is rotated (rotating adds one to the version; the old secret stops signing at once).
  The deployment key is `Erp:Integrations:SigningKey` (compose passes `ERP_INTEGRATIONS_SIGNING_KEY`; the default in
  `compose.yaml` is for the demo only; the tests have a test key). Without a key the endpoints that need a secret answer 503
  `integrations.signingKeyMissing` and deliveries fail with `signingKeyMissing`. A real deployment's key is a human gate
  (a real credential): see needs-human.
- **Retries.** The job `integrations.deliverWebhook` sends once, records the try (status, time taken, the first 1,000
  characters of the answer), and on failure queues its own next run with the back-off wait (1 min, 5 min, 30 min, 2 h, 6 h,
  12 h, 24 h; eight tries). The retry is a new job run, not a failed one, because a failed run rolls back what it wrote
  (the try's record). A redirect is a failure and is not followed. Replay (`POST /deliveries/{id}/replay`) makes a new
  delivery of the same event (same event id and body) to the same, active subscription; a delivery still being tried
  cannot be replayed.
- **Server-side request forgery.** `AddressPolicy` refuses, when a subscription is registered or changed and again on every
  send: a scheme other than https; an address with user information or a fragment; a host that is `localhost`, `*.local`,
  `*.internal`, `*.lan`, `*.home.arpa`, a name with no dot or a numeric form (`2130706433`, `0x7f.1`); an IP literal that is
  loopback, private (10/8, 172.16/12, 192.168/16), link-local (169.254/16 including the metadata address), carrier-grade NAT,
  multicast, reserved, documentation or benchmarking space, or IPv6 loopback, link-local, unique-local, documentation, 6to4,
  Teredo, NAT64, or an IPv4-mapped IPv6 address of any of those; and at registration a name that resolves to any such
  address. `WebhookSender` resolves the name itself, refuses it if **any** of its addresses is not public, and connects to
  that very address (a `ConnectCallback`), so a name cannot answer a public address to the check and a private one to the
  connection (DNS rebinding); no proxy is used and redirects are not followed.
- **Tests never reach a real service.** `Erp:Integrations:AllowPrivateAddresses` lets webhook tests deliver to a receiver on this
  machine; the application **refuses to start** with it set outside the Testing environment. The isolation and permission
  gates run without it, so they see the real policy.
- **Permissions.** `integrations.webhooks.read|create|update|delete`, `integrations.deliveries.read|replay`,
  `integrations.tokens.read|create|revoke`; rotating a secret and sending a test event are `webhooks.update`, replay is its
  own permission (it repeats an outgoing request). Reviewed in `tests/Gates/endpoint-permissions/integrations.txt`.
- **Isolation.** `IntegrationsIsolationProbe` attacks every endpoint with tenant B's ids, headers and filters; the module tests
  prove with two local receivers that one workspace's events never reach the other's address and that each workspace
  reads only its own log.

## Audit

All four tables carry the audit trigger (the gate's exemption list may not grow: `rules.auditExemptTables`). A webhook attempt is
written once by the delivery job and the application role may only insert and read it (UPDATE and DELETE are revoked), so its
audit row is its creation. `token_hint` and `secret_version` are recorded redacted: the audit trail shows that a secret was
rotated, never the value.

## Not done, and why

- Events for the other modules' records: each module adds `AddWebhookEvent` and one `PublishWebhookAsync` call where it saves
  (two modules are wired as the pattern; the others publish nothing yet and have no events to subscribe to).
- A per-subscription automatic switch-off after many failures: a person sees failures in the log and acts; an automatic
  switch-off is a policy for the owner.

## Round 1, fix 2: cells of a PDF row stay apart (2026-12-03)

The G2 report gate flagged '20002' and then '10001' in the Arabic PDF of two lists: PdfPig and other
readers join page letters in the order written and put a space only where the file has one, so a number ending
a cell ('100', '1' + '200') and a date starting the next ('01/11/2026', '02/12/2026') read as one number.
Cells are written left to right in both languages (bf134188) and now a real space glyph follows each cell's text
(`PdfPage.Space`, drawn with the cell's own embedded face; no new font). Test: `PdfCellSeparationTests`, both languages.
The gate is unchanged. Also: token hint and secret version are left out of the tenant export (secret-looking
columns), the token hint is the last four characters as they are (the token tests assert that), and the Arabic of
the job type key names the kind like the import/export keys do.
Runs: G2ReportDataTests 6 m 9 s; Gates G2, source, audit, client-state and Rules classes 182 passed (9 m 3 s);
Integrations tests 101 passed; Reports tests 67 passed; web unit tests 852 passed; Playwright integrations and
sign-in specs 19 passed. Load about 1 to 2. Processor time added: none measurable.

## Integration fix 3 (G1 attack shares)

The integrator's alone verify failed G1HttpIsolationShardTests and the judge on two checks. Causes and fixes:

- Replay: the gate takes the first own id of the table named like the route (`deliveries` becomes `delivery`) when a route has no GET at the same pattern. The table `webhook_deliveries` does not contain `delivery`, so the gate sent another table's id (404). The table is now `integrations.webhook_delivery_log` (the Initial migration is edited in place: the piece is not integrated yet; the foreign key name stays within 63 characters). A gate workspace is seeded with no delivery being retried: the gate replays the first delivery by id and a delivery in flight answers 409 (ids made in one millisecond have no order).
- Revoke: the gate repeats every write, and a second revoke answered 409. A repeated revoke now answers 200 with the token as it is (like a job's cancel); `integrations.tokenRevoked` is gone. TokenTests asserts the 200, the state and the unchanged revoke moment (a changed expectation, stricter than before: it also checks nothing changed).
- Token hint: the hint is the last four characters of the secret, which were base64url (mixed case). The G1 sort attack sends tenant B's value (`FkLQ`) and a control of the same length drawn in lower case; the list answered `list.sortSyntax` to the first and `list.unknownColumn` to the second. API token secrets are now `erpt_` plus 38 lower-case letters (`SessionTokens.GenerateApi`), so the hint has one shape. The control drawing is p00's; it is not changed. Note for p00: Corpus.ControlFor does not keep letter case.

Runs (loads 1 to 10, slot taken): G1HttpIsolationTests and the shards with the first fixes: 3 h 53 m, 5 failed (hint shape, replay in flight); shards, IntegrationsWriteSet, SessionTokens and StringGate classes after all fixes: 11 passed, 4 h 14 m wall. Integrations tests 101 passed.
