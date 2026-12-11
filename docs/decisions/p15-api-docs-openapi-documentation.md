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

## Round 4 integration fix: two pages, each checked against its own process

The merge with p17's operator console failed one test in the integrator's alone verify (log
`verify-integrator-p15-api-docs-r4.log`, kept folder `.verify-failed/20261211T184056Z-3432924`; web and e2e stages passed,
dotnet failed only `ScreenApiCallsGateTests.Every_call_the_screens_make_goes_to_a_documented_operation`, 13 calls of
`web/src/modules/platform/operator/OperatorApp.tsx`; processor time about 36,162 s). Cause: the gate checked every web source
file against the workspaces' `/api/openapi/v1.json`, but web/src builds two pages (vite.config.ts): the workspaces'
application (index.html, entry `src/main.tsx`) and the operator console (operator.html, entry `src/operator.tsx`), which only
p17's `OperatorConsoleHost` serves, on its own port and sign-in, with routes `/api/operator/*` that the workspaces' application
never maps (G2OperatorConsoleTests checks that).

Decision: the gate follows each page's import graph (relative imports, lazy `import()` and `import.meta.glob`) from its entry.
A file the operator page loads is checked against the routes `OperatorConsoleHost` maps (the console built in memory over the
gate's services; the `/api/{**rest}` 404 catch-all and the page shell are not routes); every other file, and every file the
workspaces' page loads, against the API description; a file both pages load against both. No file is skipped and nothing is
added to the not-described list, so the check is stricter than before for the console (a workspace route called from the
console's page now fails too). Not chosen: skipping the operator folder (narrows the gate), or giving the console an API
description of its own (the console is an operator tool, not part of the documented tenant API; a later piece may add one, and
the gate would then read it instead of the route table). A self-test covers the graph walk; a planted run (an unknown operator
route and a workspace route in OperatorApp.tsx, an operator route in shell/App.tsx) reported all three.

Targeted runs (fixer, 2026-12-11, load 2 to 8): ScreenApiCallsGateTests 3 of 3; the tests/Gates readers, G1TenantSourceTests,
AuditGateTests, G1ClientStateTests, ApiDocumentationGateTests, OpenApiGateTests, G2OperatorConsoleTests and the write-set
gates 104 of 104 (about 76 processor seconds); G2PermissionTests 34 of 34 (about 200 processor seconds); Erp.Modules.Integrations.Tests
105 of 105. The change adds one in-memory console build and two file-graph walks to one gate test, well under a second; no
measurable processor time for the verify.
