# p00 round 26: one table of verify test groups; documented record references; controls keep character classes

Date: 2026-12-07. Piece: p00-foundation, round 26 (serial-29). Status: accepted.

## 1. The verify's .NET test groups come from one table, and a group must run what it listed (critic r25, plant V25)

**Problem.** Round 25's dotnet stage wrote every group's filter twice: once for the partition check
(`lt ... --filter ...`) and once in the light and heavy schedule lists. The schedule guard only counted
groups. `dotnet test` with a filter that matches nothing exits 0 ("No test matches the given testcase
filter"), so `run_group` wrote `passed`. A one-letter typo in the schedule's listvolume filter
(`...~G1ListVolumeTest5`) left G1ListVolumeTests unrun with the verify green, and the
`suite.dotnetTests` minimum absorbed the two lost tests.

**Decision.** `build/test-groups.sh` (sourced by `build/verify-inside.sh` after the build):

- `test_groups` prints the groups, `name|lane|project|filter`, in schedule order (light, heavy, judge).
  It is the only place a group's filter is written. The partition check and the schedule both read the
  same table file (`$out/test-groups.txt`). The dotnet stage in `verify-inside.sh` no longer has a
  `--filter` of its own; `build/test-groups.test.mjs` checks this.
- `check_test_groups` lists every test, then each group into `$out/groups/<name>.txt`. It fails when:
  - a group selects no test;
  - the groups are not every test exactly once;
  - a test is outside the group meant for it. The membership rules (`TG_RULES`, `TG_GROUP_RULES`) are
    written as literals, apart from the filters, so a typo in a filter cannot agree with itself:
    - G1ListVolumeTests goes in listvolume.
    - G1HttpIsolationTests and G1HttpIsolationShardTests go in the http shares or http-judge.
    - G1NonInterferenceTests and G1NonInterferenceShardTests go in the ni shares or ni-judge.
    - NonInterferenceSelfTests goes in self-noninterference.
    - Gate tests stay out of `projects`, and `projects` holds no gate test.
    - The self-* groups hold only SelfTests.
- `check_group_result` runs after each group, judges included. The test methods in the group's trx
  files must equal the methods it listed, with at least as many results as listed cases. A group whose
  filter matched nothing at run time, that ran less than it listed, or that left no trx is FAILED, even
  when `dotnet test` exited 0. The comparison is per method, so a theory whose data cannot be listed
  case by case still compares. Against the 2026-12-04 alone run's kept trx files, the 1,288 names
  parsed from the trx files equal its `tests-all.txt` exactly.
- A membership rule awk cannot run is a failure, never a rule that holds. Rule patterns reach awk
  through the environment, not `awk -v`, which would read `\.` as an escape.
- The schedule checks that every group of the table was started and judged.
- Run on the real solution (Release build of this branch): '1311 tests in 15 groups: each test in exactly
  one group, the group meant for it, and no group empty'.

**Proof (plants).** `build/test-groups.test.mjs` runs the whole `run_test_groups` with a stand-in
`dotnet`. The stand-in lists and "runs" a small solution by the same filter rules: `=`, `!=`, `~`,
`!~`, `&` and `|`, with a missing trait matching `!=`. Both controls pass:
- the default layout;
- no light lanes with one heavy group at a time.

Twelve plants each fail the stage:
1. V25 itself: one letter of the listvolume filter changed.
2. The class-name variable typed wrong, so G1ListVolumeTests would run in gates-rest.
3. The HTTP shard filter typed wrong.
4. A self-test process left out of the exclusions.
5. A group dropped from the table.
6. The projects group taking the gate tests.
7. The listvolume run matching nothing although its listing did.
8. gates-rest running one test less than it listed.
9. The judge running nothing.
10. A failing `dotnet test`.
11. A membership rule made unreadable to awk.
12. A self-test group taking a test that is no self-test.

Listing faults stop the stage before any test runs.

**Cost.** The partition check already listed every group, so the listing cost is unchanged. The result
check reads each group's trx with grep and sed once (well under a second each). Processor time added:
about 0 s.

## 2. Controls keep each character's class (p13 r2 false positive B)

**Problem.** `ControlCorpus.Shape`, the HTTP attack's "value that exists nowhere", turned every letter
into a random small letter. The same was true of the company attack's `Scramble`. Tenant B's contacts
PO box `P25256` got the control `s83559`. The kernel's list sort parser answered the marker
`list.sortSyntax` (a key starts with a small letter) and the control `list.unknownColumn`. The attack
reported this as a leak with no tenant data involved.

**Decision.** Each character keeps its class:
- a capital becomes a capital, and a small letter a small letter;
- an Arabic letter becomes one of 24 Arabic letters that Arabic search does not fold into another (no
  alef forms, taa marbuta, alef maqsura, yaa, haa or waw);
- a digit becomes a digit of the same script (Western or Arabic-Indic);
- punctuation is kept.

`G1CompanyIsolationTests.Scramble` uses the same `Shape`. The corpus check ignores letter case, so the
space of controls the check can tell apart is unchanged.

Test: `ControlCorpusTests.A_control_keeps_every_character_class_of_the_value`.

## 3. Documented record references and actions on another person's record (p13 r2, missing part A)

**Problem.**
- `POST /api/approvals/requests` names any module's record by kind and id (`recordType`, `recordId`).
  The gates fill a generic uuid field with the first id of a table named like the field, else the
  tenant id. No table is called `records`, so both tenants' own writes answered 404 and the handler
  never ran to the end.
- `approve` and `reject` are refused to the sender, and the gates make every own write as the same
  administrator who sent the request.

**Decision (kernel, additive).**
- `ApiRecordReferenceAttribute` on a request property documents that it holds the id of a record of a
  kind. A kind is its table, `schema.table`, as the audit trail registers it. The kind is either fixed
  (`[ApiRecordReference("approvals.demo_requests")]`, OpenAPI `x-erp-record-kind`) or named by another
  property of the same object (`[ApiRecordReference(KindProperty = "recordType")]`,
  `x-erp-record-kind-field`). Naming both or neither is a programming error at document generation.
- `.ActsOnAnotherPersonsRecord()` on an endpoint documents that the action is refused to whoever
  prepared the record (`x-erp-another-persons-record: true`).
- Nothing in the product uses either yet. p13 adds them to its own endpoints:
  - `RecordId` of `SubmitRequest` with `KindProperty = "recordType"`;
  - `approve`, `reject` and, if it fits, `recall` with `.ActsOnAnotherPersonsRecord()`.

**Decision (gates).**
- Own writes (`TenantActivity.BuildBody`) fill every documented reference with the tenant's own record
  of that kind. The kind is the fixed one, or the documented example of the kind field. The records are
  taken in turn, so a record that can be taken once (a pending approval) is not taken twice in a row.
  An edit keeps the record's own value from the read. A kind of which the tenant has no record is a
  victim blind spot, which fails the gate.
- An own write on an endpoint marked `x-erp-another-persons-record` is made on a fresh record. The
  record is created just before, through the collection's create, by the tenant's other administrator:
  the Arabic administrator `admin.ar`, or `admin` when the Arabic one writes. Each decision therefore has
  a record of its own and is never made by the person who prepared it. This covers both tenants'
  activity, the write-after-write pairs and the non-interference writes, which all go through
  `TenantActivity`.
- HTTP attack phase 3b: for each documented reference of each body, tenant B first writes with its own
  records. Then tenant A sends tenant B's first five records of that kind in the field, with every
  other field valid with A's own records. Each answer is judged for tenant B's markers and against the
  same request naming a record that exists nowhere. A value made afresh per answer (a new record's id)
  is compared by length only, as in the parameter differential. A difference is asked again before it
  is reported as an oracle. A reference whose kind tenant B has no record of is an uncovered surface,
  which fails the gate. Phase 1's uuid-in-every-field requests are unchanged, so no endpoint is
  attacked less.

**Proof (self-tests).**
- `GateSelfTests.The_API_description_names_record_references_and_actions_on_another_persons_record`
  (gates-rest, under a second on the leaky fixture). The running app's description carries both
  extensions, and the kind is read from the documented example.
- Planted bug 63 in the leaky module: `POST /api/leaky/references` with `recordType`/`recordId`. It
  looks the record up under the caller's tenant, but keeps its title per record id in a static
  dictionary without the tenant and answers it for an id the lookup cannot find. The HTTP self-test
  (`self-http`) must find tenant B's marker in tenant A's answer to
  `POST /api/leaky/references [body recordId = tenant B's identity.users record ...]`. Without
  references, tenant B's own write would name the tenant id (404, the cache never filled) and the
  attack would send ids of any table, so the leak would go unseen.
- `POST /api/leaky/people/{id}/confirm`, marked `ActsOnAnotherPersonsRecord`, refuses the person's
  creator (from `created_by`). The self-test requires no unsuccessful own write on it for either
  tenant.
- `RecordReferenceTests` (pure) pin how references are read and filled:
  - nested arrays;
  - the kind beside the field;
  - unfilled kinds reported;
  - own records taken in turn.

**Cost.** Phase 3b runs only on bodies with a documented reference. None exists in the product today,
so the gate's run is unchanged. For p13's submit, it costs 5 records × 2 to 3 requests ×
1 reference. The own writes of a marked action create one record each.

**Not done here (named for the integrator).**
- p13's own annotations (p13's code).
- The G2 generators (`GrantEscalation.ValidBody`, the write-set gates), `G1WriteOracle` and the company
  attack still fill uuid fields generically. p13's write-set gate already resolves `roleIds`/`userIds`.
  A reference there can follow the same helper (`OpenApiDocument.FillRecordReferences`) when a piece
  needs it.

## 4. Process-wide named stores in the compiled-code scan (critic r25, T25 structural blind spot)

The r25 critic's T25 kept a searched list's total in AppContext data, reached through
`using static System.AppContext;` with bare `SetData`/`GetData`. It passed the source rule (which needs
the text `AppContext.SetData`) and both field walkers; only G1ListVolumeTests caught it.

`G1OutsideProcessStateTests` now classifies these calls by what is called, whatever the source spells:
- `AppContext.SetData` and `AppContext.SetSwitch`;
- `AppDomain.SetData`;
- `Environment.SetEnvironmentVariable`.

Only the writes are judged: they are what makes such a store, and reading AppContext data alone is what
the framework's source-generated regular expressions do for their default timeout (eight generated
`Utilities` constructors in the product call `AppContext.GetData`).

Any product method that calls one must be reviewed in `tests/Gates/outside-process-methods.txt`. The
product calls none. Three planted methods cover the three writes, and `g1.outsideProcessPlantsCaught`
rises from 37 to 40.

## Ratchet

- `suite.buildTests`: 22 → 38 (16 test-groups tests).
- `suite.dotnetTests`: 1,287 → 1,311 (the listing of this branch, timing budgets left out: 6 new gate tests and the tests merged since the last raise).
- `g1.outsideProcessPlantsCaught`: 37 → 40.

No maximum changed.
