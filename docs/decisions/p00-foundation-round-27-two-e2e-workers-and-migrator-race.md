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

### Other order effects the two-worker runs showed, and their fixes

- **The top bar's palette field at 1366 px** (`design.spec.ts` "Arabic fits at 1366"): tenancy.spec adds a
  company, every administrator gets it, and with six companies the one-click company chips squeezed
  the palette field to its 200 px minimum: "189 > 91" in Arabic, and English was cut too (234 > 87).
  Serially design.spec always ran before tenancy.spec, so it never saw six companies. A product fault,
  not the test's: at 1280 px and wider the palette field now keeps its whole text (`min-width:
  min-content`, styles.css) and the chips give way first onto the line the bar already hides
  (tenancy.css's own mechanism). Probed on the stack with six companies: Arabic and English 1366 px and
  Arabic 1280 px show the whole text with 3, 3 and 2 chips, 1920 px all 5, the bar never overflows.
  Below 1280 px nothing changed.
- **The settings lists at 1366 px in Arabic** (`every list in the navigation`): the branches list
  scrolled sideways once tenancy.spec's company `E2E-123456` (10 characters) was listed beside the
  seeded ones. tenancy.spec now names its company `E` and six digits, no wider than the seeded codes
  (ALN-DXB), so the lists hold nothing wider than the seed whatever the order.
- **A role below the rows the list draws** (`identity.spec.ts` "a user who may change roles but not
  delete them"): the test clicked its new role in the roles list, which draws only the rows in view;
  with both workers' roles listed (and on a stack reused for several runs) the role was below them and
  the click waited out the test. The test now types the role's name in the list's search first, then
  clicks the same row and checks the same things.

### Measurements

Builder runs of the whole Playwright suite (211 tests) against the builder's own stack, built and seeded the way
the verify's e2e stage builds it (2,000 users, `ERP_SEED_WORKER_USERS=2`), on the shared 32-thread machine
while other builders worked (load 10 to 17). "Client" is Playwright and Chromium (user + system time of the
run); "stack" is the app, worker and database containers (their cgroups' usage).

| Run | Workers | Stack | Result | Wall | Client CPU | Stack CPU |
|---|---|---|---|---|---|---|
| r26 critic's verify (reference) | 1 | fresh | 202 passed | 16.1 min (Playwright) | e2e stage 1,042 s in all | |
| run 1 | 2 | fresh | 201 passed, 4 failed, 6 not run | 8.0 min | 301 s | |
| run 2 | 2 | fresh, second set renamed | 210 passed, 1 failed (this round's own new check) | 8.9 min | 329 s | |
| run 3 | 2 | reused | 210 passed, 1 failed (palette field, six companies) | 8.8 min | 334 s | 121 s |
| run 4 | 2 | reused, rebuilt | 209 passed, 2 failed (branches list, role below the drawn rows) | 9.0 min | 351 s | 159 s |
| run 5 | 2 | fresh | 210 passed, 1 failed (this round's search edit, fixed) | 9.1 min | 368 s | 160 s |
| run 6 | 1 | fresh | 211 passed | 16.9 min | 303 s | 146 s |
| run 7 | 2 | reused after run 6 | 211 passed | 8.7 min | 302 s | 113 s |

Each failure above was read, its cause found and fixed (sections above); none was retried away, and no
timeout changed. Two workers halve the suite's wall time (16.9 to 8.7 minutes on the final run, about 490 s off
the verify's wall time, since the e2e stage starts once the dotnet stage ends). Processor time stays about
the same: the client 302 s against 303 s serial at the quieter moment (up to 368 s at load 17), the stack
113 to 160 s against 146 s.

**Not done by this builder: the two alone `./erp verify` trials.** The owner's builder rule (#41) is a
targeted suite only, and the integrator's alone run is the first full verify. The lead's note asks for
two alone verifies with every test passing before two workers become the rule, with wall and processor
time before and after: the integrator's two alone runs of this merge (#68 asks for two anyway when the
maximum moves) are those trials; the "before" is the r26 critic's alone verify (6,906 s wall, e2e stage
1,042 s processor time, 30,678 s in all at load up to 31). If two workers make any test flaky there, the
switch back is `ERP_E2E_WORKERS=1 ./erp verify` (the same specs, one worker, first set of people only),
and the failing test's cause is to be found, not retried.

**The two alone trials (integrator, merge 9b9c9347, 2026-12-10).** Both `ERP_VERIFY_ALONE=1 ./erp verify`
runs passed every test with two e2e workers (Playwright: 211 passed in 8.6 minutes each time); the only
ratchet failure in each was verify.cpuSeconds. Other work on the machine beside the verify was about
53 % of its processor time in both runs (peak load 32 and 34 on 32 threads), so the walls are not quiet ones.

| Run | E2E workers | Verify wall | Verify processor time | dotnet | web | e2e stage | Playwright wall |
|---|---|---|---|---|---|---|---|
| r26 critic's verify (before) | 1 | 6,906 s | 30,678 s | | | 1,042 s | 16.1 min |
| integrator alone run 1 | 2 | 6,557 s | 31,766 s | 27,364 s | 3,233 s | 1,063 s | 8.6 min |
| integrator alone run 2 | 2 | 6,883 s | 34,536 s | 29,808 s | 3,559 s | 1,063 s | 8.6 min |

The e2e stage's processor time stays where it was (1,063 s against 1,042 s); the rise in the total is
the dotnet stage's, which varies by about 2,500 s between these two runs of the same tree. The
maximum went to 31,800 s (the lower run, under #68 and #54).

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
Repeated run: five repeated runs of `MigratorModelRaceTests` (5 to 6 s each, all passed) and three repeated runs of
the two ImportExport classes whose fixtures start together (`TenantExportFailureTests` with
`BrokenStorageFixture` and `ImportDuplicateTests` with `ImportExportFixture`; 6 of 6 each time); the
whole `Erp.Kernel.Tests` project passed (307).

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

## 5. Integration fix: every company chip and the palette field's whole text at 1600 px

The integrator's pre-check (built-ours health check on a clean verify-like stack, runs 1 and 2) failed
on `switch-company`, pointer variant: `.workplace-chip[data-company="DEMO-MFG"]` was in the page but on
the line the top bar hides. Reproduced alone (`--task switch-company`, no other task first): the set-up
leaves six active companies (ALN-AUH, ALN-DXB, ALN-FZE, ALN-SHJ, DEMO-TRD, DEMO-MFG), so five chips, and
section 2's `min-width: min-content` on the palette field took the room the fifth chip had. Measured at
1600 px (English, working in ALN-DXB): the chips needed 455 px and had 337.

Two causes, both fixed without giving up the field's whole text (design.spec's 1366 px check) or the
one-click switch (the task's measured path; the driver is unchanged):

- **The chips were never as small as tenancy.css says.** Its `.workplace-chip` rule (26 px high, 6 px
  padding, 12 px text) has the same specificity as the shell's `.button`, and styles.css is loaded
  after tenancy.css, so every chip was a full-size control (28 px, 12 px padding, 13 px text) clipped
  at the bottom by the 26 px line (8 px in the comfortable density). The rule is now
  `.workplace-quick .workplace-chip`: the five chips need 371 px.
- **The field's key hint counted in its minimum.** At 1280 px and wider the hint (`Ctrl K`) now sits in
  its own box (`.palette-trigger-keys`, AppShell.tsx) that takes no room of its own (width 0, flex 1)
  and fills what the bar leaves; the field's minimum is its icon and its whole text. When the bar is
  short, the hint gives way first, whole or not at all, by the chips' own mechanism (it wraps past an
  empty first item onto a line pushed out of the clipped box); then the chips give way, as before.
  The hint stays in the status line ("Ctrl K Commands") and in the field's `aria-keyshortcuts` and
  title. Below 1280 px the box is `display: contents` and nothing changed.

Measured on the stack with six companies (palette text needed/shown, chips on the bar's line):

| width | English | Arabic |
|---|---|---|
| 1280 | 230/230, 3 chips, no hint | 190/190, 3 chips, no hint |
| 1366 | 230/230, 4 chips, no hint | 190/190, 4 chips, no hint |
| 1600 | 230/230, 5 chips, no hint | 190/190, 5 chips, no hint |
| 1920 | 230/230, 5 chips, hint | 190/190, 5 chips, hint |

The page never scrolls sideways and the field's own box is never cut (scrollWidth = clientWidth).

Runs (private stack `b-p00-foundation`, 2,000 users, `ERP_SEED_WORKER_USERS=2`, generated users only):
`switch-company --health` failed before the fix exactly as the integrator saw and passed after it
(pointer: one click); Playwright design, tenancy and shell specs with 2 workers on a fresh stack: 79
passed, 2 failed (below); then `--task built --health`: 28 of 28 verified (also 28 of 28 on the stack
before it was recreated); web unit tests 881 passed; the source, allowlist and client-state gates (41
tests, through verify-slot) passed; palette and tenancy plant self-tests all caught.

The 2 failures of that subset run are `shell.spec.ts` "every shell screen and dialog meets the
accessibility basics" (en, ar): on a fresh stack the Full export screen has no export yet, so it shows
no table row. In the whole suite `importexport.spec.ts` makes the first export long before
`shell.spec.ts` starts (files are handed out in order), so it passes there, as in the round's
two-worker runs; it is an order dependency the two-worker suite still has, noted for the critic. The
fix does not touch it.

Processor time this fix adds: none measurable (CSS and one wrapper element).

## Processor time this round adds

- Two e2e workers: Chromium and the app serve two sessions at once; the stage's processor time is
  expected near the serial one (the same tests), see the measurements above.
- `MigratorModelRaceTests`: about 10 s (80 fresh EF providers and model builds).
- The G2 current-user test: under a second (about 25,000 in-memory checks).
- Seeding a second set of named people on the verify stack: ten users and their access rows.
