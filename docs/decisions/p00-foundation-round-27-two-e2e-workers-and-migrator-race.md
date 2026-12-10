# p00-foundation round 27: Arabic first sign-in, two end-to-end workers, the migrator's model race

## 1. The step that finishes a first sign-in speaks the person's language (critic r25, r26 biggest gap)

An Arabic-speaking owner created with `--language ar` signed in on an English office PC and was asked to
choose a new password in English, left to right; only home switched to Arabic afterwards. The sign-in
screen follows the device's language, and the 409 `auth.passwordChangeRequired` answer did not say the
person's own.

Now `SignInOutcome.PasswordChangeRequired` carries the account's language. The 409 answer's text is in
that language, and the answer names it (`"language": "ar"`). The screen (`kernel/session.tsx`,
`SignInPage.tsx`) switches to it as the step opens, so the labels, the notice and the direction are the
person's from the step's first frame, and the keyboard stays in the new-password field. A switch of
language while the step is open also keeps the keyboard there.

Why it is safe: the answer comes only after the e-mail and the set-up code (or temporary password) were
verified, exactly as the step itself; a wrong code is the plain `auth.signInFailed` answer with no
language (tested). Telling a person who has just proven the code their own language reveals nothing
new.

Tests: `UserLifecycleTests.An_invited_user_signs_in_once_with_the_set_up_code_and_chooses_a_password`
(the 409 names `ar` and its title is Arabic, for a request without a language and for `Accept-Language:
en-US`; a wrong code has no language), and two web unit tests in `SignInPage.test.tsx` (an Arabic
account on an English screen: `lang` ar, `dir` rtl, Arabic labels and notice, focus in the new password;
an English account stays English and an unknown language is ignored).

## 2. Two Playwright workers in the verify's end-to-end stage (owner decision #80)

On the 32-thread machine the dotnet stage takes about 5,200 s and the serial end-to-end stage about
1,650 s after it (16.1 minutes of Playwright alone in the r26 critic's run), so the e2e stage decided the
wall time. `./erp verify` now runs it with `ERP_E2E_WORKERS` workers (default 2, a whole number from 1
to 8; `tests/e2e/playwright.config.ts` reads it, default 1 outside verify). Files are shared out between
the workers; the tests of one file still run in order in one worker (`fullyParallel: false`), so no
file's own order assumptions changed. Retries stay 0; no test, assertion or timeout was removed or
loosened, and the compare-harness health check after the suite is unchanged.

What made the specs safe beside each other:

- **Each worker its own people.** Before, every spec signed in as the same five seeded people, and many
  change what belongs to the person: preferences (language, theme, density, digits) kept on the server,
  the working company, saved views, passkeys, sign-in budgets. The verify stack now seeds one set of the
  named people per worker (`Erp:Seed:WorkerUsers`, set by `./erp` from `ERP_E2E_WORKERS`;
  `SeedPlan.WorkerUsers`, `SeedPlan.PersonLocal`), with the same roles, company access, company roles,
  working company and language as the first set (`IdentitySeeder`, `TenancyAccessSeeder`,
  `IdentityCompanyRoleSeeder`). Default 1: `./erp up`, the demo and every .NET test fixture are
  unchanged. `specs/demo.ts` maps `users.*` to the worker's own set (`test.info().parallelIndex`).
- **The other sets share no word with the first.** The suite looks the seeded people up as records by
  address and by name ("viewer@alnoor", "haddad omar viewer", "فاطمه الزعابى") and expects exactly one
  match; every search word must occur in a field. A first try named the second set admin.w2@ and
  "Mariam Al Mansoori 2", and three lookups found two people. The second set is now `w2.chief@`,
  `w2.chief.ar@`, `w2.reader@`, `w2.guest@`, `w2.bookkeeper@`, named "Noura Ketbi 2", "Shamma Nuaimi 2",
  "Khalid Rahman 2", "Salma Yousef 2", "Aisha Marri 2" (Arabic names likewise). A test that looks a
  seeded person up and checks what it found uses `seeded.*` (the first set's records, only read); a test
  that checks the signed-in person's own name uses `personName(...)` (the worker's).
- **Tenant records a test changes are its own.** `audit.spec.ts` renamed the seeded Staff role and gave
  it a 100-character Arabic name while `navigation.spec.ts` opens Staff by name and checks its Arabic
  name and that the search finds one role. The audit tests now create their own role (`Audit e2e ...`,
  renamed `Log e2e ...`; no name contains "Staff") and check the same history lines on it.
- **The sign-in limit.** Behind the stack's gateway address each account typed is a client of its own
  (`SignInRateLimit`), and each worker signs in as its own people, so each worker's existing budget
  (20 a minute per process, `paceSignIn`) still holds; the address's shared ceiling is 600 a minute.
- **The one spec this piece may not edit.** `client-isolation.spec.ts` (p04's) signs in as the first
  set's administrators of both workspaces by their literal addresses and changes their language and
  digits. It runs in its own Playwright project, `chromium-alone`, the `teardown` of the main project:
  it starts after every other spec has finished, whether or not one failed, and runs alone (checked: a
  teardown project runs after a failing main project). p04 may move it to `users.*` later; then it can
  join the others.

### The design.spec.ts:321 order effect

`every list in the navigation shows no cut text` failed on `/audit/log` in both first two-worker runs,
as the lead's note foresaw: "lists that scroll sideways ... while record is 174px and needs 74px" (and
"fields" in the lead's report). A probe on the stack: the audit log draws 32 rows at 900 px; the list
sizes a free-text column for every row it drew (up to 40rem of text), and the test judged a column's
need by the first 25 rows only. Its 'fields' column was 463 px for a 450 px value in row 32 while the
first 25 needed 406 px: flagged as room it does not need. Other specs' long audit rows decide whether
such a row lands in rows 26 to 32, so the test depended on order and on the other worker. The grid
measure now judges every row the list drew, for both checks: the cut check covers rows 26 to 32 too
(stricter), and the spare-room check compares a column with every value it was sized for.

The product side of the same order effect: a cut cell asked for its width plus what its text lacked,
capped at 40rem for the whole cell, while the test exempts only text wider than 40rem. A value between
40rem less the cell's padding and 40rem stayed cut by a few pixels. `valueRoom` (ListView.tsx) now caps
the text at 40rem and adds the cell's own padding and border (unit tests in `ListView.test.tsx`).

### Measurements

MEASUREMENTS

## 3. The migrator's intermittent 'model must be finalized' failure

p10's first integration verify: both `TenantExportFailureTests` failed in
`BrokenStorageFixture.InitializeAsync`, inside `DatabaseMigrator.MigrateAsync -> Migrator.MigrateAsync ->
ValidateMigrations -> HasPendingModelChanges -> GetRelationalModel`, 18 s into the projects group, while
another fixture of the same project migrated its own database.

Cause, read from EF Core 10.0.12's own code (decompiled):

- Every owner context of a type in a process shares one internal service provider (same options shape),
  so one cached design-time model (`ModelSource.GetModel`, initialised under its lock before caching).
- That model's relational model is built lazily: initialisation stores a factory annotation
  (`Relational:RelationalModelFactory`); `RelationalModelExtensions.GetRelationalModel` reads
  `Relational:RelationalModel`, and if absent reads the factory, takes a lock on it, builds, stores the
  model and removes the factory.
- A thread that read "no model" just before another stored it, and reads the factory just after the
  other removed it, throws `ModelNotFinalized` ('The model must be finalized and its runtime dependencies
  must be initialized before GetRelationalModel can be used'). A probe confirmed the model is lazy
  (`rel=False factory=True` on a fresh provider) and the build takes about 29 ms for the kernel context.

Fix (`DatabaseMigrator.PrepareDesignTimeModel`): before `MigrateAsync`, each owner context builds its
design-time relational model under one process-wide lock. Once built, `GetRelationalModel` returns it
from its first read and never touches the factory, so the migrations themselves run in parallel as
before. The cost is one lock per context type per process, a few milliseconds.

Proof: `MigratorModelRaceTests` builds a fresh EF service provider per round (a never-used design-time
model shared by every context of the round, asserted), lets 12 contexts reach it at once with arrivals
spread over the build, 40 rounds each for the kernel and the identity contexts, through the migrator's
preparation; every context gets the one relational model. The race itself cannot be forced from outside
EF Core (a thread loses only when it is paused between two reads exactly while another finishes); the
same test without the preparation, scaled to 64 to 96 contexts and 300 to 400 rounds, did not lose on
this machine at load 20, which is why the fix rests on the code reading and not on a failing control.
Repeated run: REPEATED

## 4. Gate backlog rows 28 and 29: the current user holds exactly its session's permissions

Plants P24c and P24b changed `HttpCurrentUser.Has` (a resource's `.read` taken as held with any other
permission on it; `jobs.jobs.output` taken as held with `jobs.jobs.read`) and passed every G2 test, since
an endpoint's own permission is checked by the policy handler, not by `Has`. Modules use `Has` for every
rule finer than the endpoint's permission (a field only a holder of another permission sees, a job's
output). `G2PermissionTests.The_current_user_holds_exactly_the_permissions_its_session_carries_and_no_other`
resolves the real `ICurrentUser` for a principal built as the session handler builds it, holding each
catalogue permission alone, none, and all: `Has` answers yes for exactly the held ones, for every
catalogue permission and for near misses (upper case, the resource prefix, a longer name, a trailing dot,
a leading space, a wildcard), `ClaimsPrincipal.HasPermission` likewise, and `Permissions` lists exactly
them. P24b planted by hand: the test fails with 'holding jobs.jobs.read: Has("jobs.jobs.output")
answered True'. Row 31 (a field-level read rule inside one endpoint, /api/audit/actors e-mails) is not
closed by this: it needs a gate that knows which fields each permission shows, which no shared part
describes yet.

## Processor time this round adds

- Two e2e workers: Chromium and the app serve two sessions at once; the stage's processor time is
  expected near the serial one (the same tests), see the measurements above.
- `MigratorModelRaceTests`: about 10 s (80 fresh EF providers and model builds).
- The G2 current-user test: under a second (about 25,000 in-memory checks).
- Seeding a second set of named people on the verify stack: ten users and their access rows.
