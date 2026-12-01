# p17: how a module is switched on and off

Decision date: 2026-12-01. Piece p17 (needs-human #43).

## Decision

- A module declares itself with four virtual members on `ErpModule` (additive; core modules need no
  change): `Switchable` (default false: the platform core, always on), `NameEn`, `NameAr` and
  `Requires`. The module catalogue refuses, at start-up, a switchable module without an English
  and an Arabic name, a core module that needs something, and a module that needs one registered later.
- One place decides: `ModuleSwitchState` (kernel, scoped), fed by `ITenantPlanSource` (implemented by the
  platform module, one statement per request, cached for the scope). A request that touches no switchable
  module still asks once per authenticated request (one small indexed read; core modules cost nothing more).
- Four enforcement points, each independent of the others:
  1. **Endpoints.** Every module's route group carries `ModuleOwnerMetadata`; a middleware between
     authentication and authorisation answers a request to an endpoint of a module the tenant has off
     with the answer of an unknown route (404, problem code `notFound`, same title and type). Nothing about
     the module leaks: no 403, no 401 after sign-in.
  2. **Permissions.** The session authentication handler removes the permissions of off modules from the
     claims (and the sign-in response does the same), so menu entries, screens, the command palette and
     every `RequirePermission` check lose them. The role endpoints refuse to grant them (400, as an unknown
     permission) and leave them out of the permission list; a role that already holds one keeps it, stored
     but ineffective, so turning the module on again restores it.
  3. **Jobs.** The job runner skips kinds of job whose key starts with an off module's name (claim query and
     schedule timer both), `IJobQueue` refuses to queue one, the start and schedule endpoints treat it as
     unknown and `GET /api/jobs/types` leaves it out. A job already queued waits untouched and runs when the
     module is turned on again.
  4. **Data.** Turning a module off never deletes anything: the module's rows stay under row-level
     security, and everything comes back as it was when it is turned on.
- The gate `ModuleSwitchGateTests` proves the wiring for any module added later: every endpoint is in the
  module's route group and needs a permission of the module, every menu entry too, every kind of job starts
  with the module's name; planted violations are caught (self-test); and the gate workspace that has the
  module off attacks every endpoint of it with every method and gets the unknown-route answer each time.
  The gate pair is seeded with workspace A on the full plan (every module) and workspace B on the starter plan (none).

## Why

A single metadata mark plus a permission prefix is cheaper and harder to forget than a per-endpoint filter:
a new module cannot map an endpoint outside its group (`EndpointMaps` is the only way), and the gate checks
the rest. 404 rather than 403 follows the spec (nothing about the module may leak). Reading the plan with the
session keeps one extra statement per request; caching across requests was rejected because "off" must take
effect at once and a second process would be stale.

## Cost

One statement per authenticated request on a deployment with a switchable module (the demo module). Processor
time added to verify by this round: the gate class (about 40 requests), 13 integration tests and 2 job tests in
Erp.Modules.Platform.Tests / Erp.Modules.Jobs.Tests, the web screens' tests; the G1/G2 shares gain two endpoints
and one table each for platform and demo.
