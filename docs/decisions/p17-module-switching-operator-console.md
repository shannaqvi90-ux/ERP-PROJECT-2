# p17: the platform operator console

Decision date: 2026-12-07. Piece p17, round 3 (needs-human #43, #44). Critic r2's biggest gap: no operator console.

## Decision

- **A process of its own, not a part of the workspaces' application.** `Erp.Host platform console` builds a small web
  application (`OperatorConsoleHost`) on the product's own services (modules, plans, strings) and serves it on its own port.
  Compose runs it as the service `operator`, the same image as `app` and `worker`, published on `127.0.0.1` only
  (`ERP_OPERATOR_PORT`, default the web port + 2): operators reach it from the host or through their own tunnel. The
  workspaces' application maps none of its routes (`/api/operator/...` there answers the catch-all 404), and the image
  serves the console's page (`operator.html`) only from the console's web root (`operator-root`); the application's web
  root has no `operator.html`. So no workspace user can reach it through the product's address at all.
- **Its own identity.** Operator accounts live in `platform.operators` (the platform's people, not any workspace's users):
  e-mail, name, language, a password hash (the product's PBKDF2), and a subset of two operator permissions. Sessions are
  `platform.operator_sessions` (only the SHA-256 of a 256-bit token, 8 hours, revocable), carried in the cookie
  `erp_operator` (HttpOnly, SameSite=Strict, Secure on HTTPS). Unsafe requests need the `X-Erp-Request` header (as on the
  application). Five wrong passwords in a row pause the account for 15 minutes (kept in the account row, not in process
  memory); an unknown address gets the same refusal after the same hashing work.
- **Its own permissions.** `operator.console.read` (see every workspace, the operator log, the deletion records) and
  `operator.console.manage` (create, change plan and modules, suspend, reactivate, close, take a closing workspace's full
  export). No module registers them, so no workspace role can grant them (a role naming one is refused like any unknown
  permission) and no workspace session holds them. Every console route declares exactly one of them, reads the read one and
  changes the manage one, or is on the reviewed list of routes open without a session (sign-in, sign-out, the page, the
  404 catch-all): the console refuses to start otherwise (`OperatorConsoleHost.AuthorisationProblems`, gate
  `G2OperatorConsoleTests` with planted self-tests and `tests/Gates/operator-console-anonymous.txt`).
- **Least privilege in the database.** The console holds the application role (`erp_app`) and its own login role
  `erp_operator`, never an owner or administrator connection. `erp_operator` is not superuser, has no BYPASSRLS, owns
  nothing, is a member of nothing; it may read five columns of `tenancy.tenants` (id, code, both names, status; one reviewed
  SELECT policy) and its own tables with exactly the rights signing in, signing out and the log need. Every change to a
  workspace is made as `erp_app` bound to that one workspace (`OperatorWork`), so row-level security applies to every
  statement and the workspace's own audit trail records it with the actor kind `operator` (shown as "Platform operator")
  and the correlation `operator:<e-mail>:platform-<action>`. G1DatabaseIsolationTests pins the role's rights column by
  column. Accounts are made and changed only by the operator's command line (`./erp platform operator-add | operator-disable
  | operator-password | operator-list`, administrator connection); the console cannot make or widen an account.
- **Audited.** Every sign-in, sign-out and change, done or refused, is a line of the operator log (`platform.operator_events`:
  who, when, which workspace by id, the outcome and a short detail), shown in the console's Operator log and in each
  workspace's panel. The log holds no workspace data beyond the workspace's id, which the deletion clears.
- **The screen.** One page, keyboard first and dense, in the design system's tokens: Workspaces (filter with `/`, arrows and
  Enter open a workspace, `Alt+N` a new one), each workspace's panel (state, plan, use against each limit, modules with
  on/off, plan change, suspend, reactivate, close with the retention period, the full export while closing, the workspace's
  log lines), Operator log and Deletions (`Alt+1/2/3`), English and Arabic (`Alt+L`; the operator account's language is the
  default and the server's messages follow it).
- **The same rules as the command line.** The console and `./erp platform ...` call the same `PlanService` (plan, modules,
  suspend, reactivate, close, licence) and the same `IWorkspaceProvisioning` (tenancy's public contract, now also behind
  `./erp tenant create`).

## Why not in the workspaces' application

Mapping the console into the application would put a second authentication scheme, a cross-workspace directory connection
and operator routes beside every workspace's requests; one mistake in its authorisation would be reachable from the
internet by every workspace user. A separate process on a loopback port keeps the application holding only `erp_app`
(as before) and makes "never reachable by a workspace user" a property of the deployment as well as of the code. The cost
is one more small container (the same image) and a second page build.

## Odoo

Odoo Community has no operator console: a database manager page (`/web/database/manager`, protected by a master password)
lists databases and creates, duplicates, backs up and drops them, with no plan, modules or use per customer. Turning a module
on for one company in Odoo is installing an app for the whole database (Apps, search, Install), which changes it for every
company of that database. Ours: the operator console, filter to the workspace (`/`, type, Enter), "Turn Team notes on"
(one button), and the workspace's people see the module at their next request; the workspace's administrator sees which
modules it has (Ctrl+K, "plan", Enter). The comparison harness has no task for these (gauntlet/compare/tasks/ holds none for
p17 and p01 is frozen), so they are routed to the lead, not measured here.

## Processor time

This round adds the console's .NET tests (11 tests over the existing platform pair, ~10 s), `G2OperatorConsoleTests` (one
new gate pair: about 30-60 s of set-up), one G1 database test, four Playwright tests, and to every verify stack one more
container (the console) plus two short `compose run` steps (the demo operator account and, once, the demo licence key).
Estimated at 150-300 s of processor time in an alone verify.

## Integration fix (round 3): no pool of the console's own

The r3 integrator's alone verify (log `verify-integrator-p17-module-switching-r3.log`, kept folder
`.verify-failed/20261208T204316Z-75385`) failed one test of 346 in gates-rest:
`BulkTimeoutGateTests.Only_the_seed_runner_and_the_platform_build_the_application_pools`, because `OperatorStore` built
an `NpgsqlDataSource` (`NpgsqlDataSource.Create`). Only `ErpDataSources`, `ErpPlatform` and `SeedRunner` build
application pools, and that gate belongs to p00, so the gate and its allowed list are unchanged.

Decision: `OperatorStore` keeps only the erp_operator connection string (still refused for any other user name) and
opens one `NpgsqlConnection` per call through a single helper, `OpenAsync`, as `OperatorTenantDirectory` and
`JobRunner` already do; Npgsql pools those connections per string, and no pool is configured by hand. The store is no
longer `IAsyncDisposable`. The piece's own review lines in `tests/Gates/tenant-bypass-sources.txt` were re-counted:
`connection-string OperatorStore.cs` 3 -> 4, and the `data-source OperatorStore.cs` line removed (no use left).

Fixer's targeted runs on the merge of 998a9a3c (2026-12-09, load 1 to 8, 32 threads): the gate classes that read
`tests/Gates/` plus `BulkTimeoutGateTests` and `GateSelfTests` through the slot script, 197 of 198 passed; the one
failure, `GateSelfTests.The_database_check_catches_a_unique_index_across_tenants` (23505 creating its planted index),
came from running the self-http tests in the same process as the gates-rest ones, which the verify never does (they
share the planted fixture and the HTTP attack changes e-mails); `GateSelfTests` run as the gates-rest group runs it
(Process not self-*) passed 23 of 23. `Erp.Modules.Platform.Tests` 25 of 25, web unit tests 873 of 873, and the
Playwright specs `operator-console` and `modules` 6 of 6 on a stack of this branch. Processor time added: none
measurable (the same queries, one connection open from the pool per call).
