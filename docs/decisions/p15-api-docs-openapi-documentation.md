# p15 — The API description documents every operation, and a gate keeps it so

Date: 2026-12-01. Piece: p15-api-docs. Status: accepted.

## Decision

- Everything that makes an operation fully documented is done once, in the kernel
  (`Erp.Kernel/Hosting/ApiDocumentation.cs`), not endpoint by endpoint:
  - a description that names the permission (`` `x.y.z` ``) and how to sign in (cookie with `X-Erp-Request`, or
    `Authorization: Bearer` with a session token or an API token), or the reviewed reason an operation is anonymous;
  - the standard answers: 401 and 403 for a permissioned operation, 400 for one with a body or query, 404 for one with a
    route id, 429 where the endpoint is rate limited, 500 for all, each an `application/problem+json` answer that points
    at one `Problem` schema (RFC 9457 plus the platform's `code`, `traceId` and per-field `errors`);
  - a description for every parameter (a known name's text, or "the id of the record" for a path id);
  - an example request body and an example success answer made from the schemas, using each property's `ApiExample`
    first, then its enum, then a value of its type and limits; a string with a pattern and no `ApiExample` is left out
    of the example rather than shown with a value it would refuse.
- The pass that adds answers and examples runs as a **document** transformer, after every operation's own transformers
  (an endpoint's own `AddOpenApiOperationTransformer` adds its parameters last; an operation transformer saw none of them).
- `ApiDocumentationGateTests` (tests/Erp.Gates.Tests/Rules) checks the served document operation by operation: summary of
  at least 12 characters, description beyond the summary that names the permission, unique operation id, a tag, a success
  answer, the answers above, every parameter described, the example request and answer present and valid (required
  properties present, enum, maximum length and pattern kept), and the `Problem` schema used by every error answer.
- `ScreenApiCallsGateTests` reads the web source (not a browser run) and fails when a call a screen makes (`api("PUT", ...)`,
  a `fetch`, a download link, an endpoint kept in a constant) goes to a path, or for `api(...)` calls a method, that the
  description does not document. A path part the code computes (an id, the key of a list or of a kind of record that a module
  routes one by one) matches any documented segment. The only route left out is the description itself. Ratchet minimums:
  `rules.screenSourceFilesScanned`, `rules.screenApiCallsChecked`.
- The interactive reference is a screen of the app (`/integrations/api`, G then P): it reads `/api/openapi/v1.json`, groups
  operations by area, searches by path, summary and permission ("/" focuses the search, arrow keys move, Enter opens),
  shows parameters, the example request, every answer, a curl line and, for a read, "Try it with my session". It needs
  `integrations.tokens.read`: every web route must name a permission (router.test), and an extra permission that guards no
  endpoint would be orphaned. The document itself stays anonymous, as before.

## Why

- The description is generated from the code, so it cannot drift; doing the common parts in one transformer means a new
  endpoint is documented the day it is mapped and the gate fails only for what is really missing (a summary).
- A call that the description lacks is a screen the API cannot reproduce: the goal says a user can do through the API
  whatever a screen does, so the check starts from the screens.

## Cost

Measured on the gate project: the document is built once per process (as before); the extra pass adds a few tens of
milliseconds once. The gates read the document once each. No extra processor time per request.
