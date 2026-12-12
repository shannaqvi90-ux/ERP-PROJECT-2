# p00-foundation round 29: the processor-time ratchet judges efficiency, not size

Round 29 (wave serial-31-early-b, a build-only run on top of round 28's unintegrated head 555a9166).
Owner decision #86 (2026-12-11): p15 and p13 each passed every test and failed only verify.cpuSeconds,
because the shared gates attack every new endpoint (p13: endpoints 307 -> 395, tenant A's requests
2.40 M -> 3.89 M) while the processor time per request did not change. The ratchet must judge cost per
unit of attack work.

No maximum was set or changed here. No full `./erp verify` and no alone slot were used (owner decision
#41; serial-30's integrations hold them). The r26 critic's biggest gap (the Arabic owner's first set-up
step in English) was closed in round 27 (4561a43f) and is still in place after this round's merge.

## 1. What is judged, and by what unit

`build/efficiency.mjs` computes nine lines from a run's kept folder; `build/ratchet-check.mjs` prints them
every run and judges a line when `gauntlet/ratchet.json` has a maximum `verify.efficiency.<line>`. A line
without a maximum is printed "report only, no maximum set". A judged line that cannot be measured (a
share's result file or a group's work file missing) fails: the check would be blind. A maximum named for
a line that does not exist fails too (it would judge nothing).

| line | processor time (own processes only) | divided by |
|---|---|---|
| `g1HttpMsPerRequest` | the four G1 HTTP shares and their judge (`cpu-group-http-*`) | requests the shares sent: tenant A's attack requests + tenant B's victim requests (`Counters.Requests + VictimRequests` of each share's result file) |
| `g1NonInterferenceMsPerRequest` | the three non-interference shares and their judge | requests the shares sent (`Requests`) |
| `gatesRestMsPerRequest` | gates-rest (G2 matrices, rule gates, the other G1 classes) | requests its test hosts served (new: `Erp.Testing.VerifyWork`) |
| `selfHttpMsPerRequest` | self-http | requests its test hosts served |
| `gateOtherGroupsSeconds` | listvolume, self-company, self-noninterference and any gate group added later | absolute |
| `dotnetBuildAndModuleTestsSecondsPerTest` | the .NET stage minus every gate group (build, listing, partition check, the module test projects) | module tests listed (`groups/projects.txt`) |
| `webSecondsPerTest` | the web stage (`cpu-web`) | web unit, harness and build tests passed |
| `e2eSecondsPerTest` | the e2e stage (`cpu-e2e`) | end-to-end tests passed |
| `timingSeconds` | the timing stage | absolute |

`verify.cpuSeconds` is printed every run as before and **still judges** until the owner moves it: the
ratchet file may now carry `"reportOnly": { "verify.cpuSeconds": "owner decision #86: ..." }`, which the
check accepts only when the reason names an owner decision (`#<n>`) and the key is still a maximum (the
maximum stays in the file and may still only fall). With that entry the line prints "report only: <reason>"
and judges nothing. This round does not add the entry: making a maximum report only is the owner's and
the lead's step at integration.

Report only, printed beside the lines: each HTTP share's ms per request; seconds per attacked endpoint;
each other gate group's seconds; the G2 grant and deny matrices' permission-endpoint cells and gates-rest's
ms per cell; requests served by every group (a cross-check of the shares' own counts); each group's test
PostgreSQL time from the run's own container report (round 28's sampler, now split by group).

### Why per request and not per endpoint (the HTTP attack)

From the 16 kept runs on the new processor (2026-12-08 09:39 to 2026-12-11 11:59, every one with all four
shares; alone integrator runs and critic runs at load 10 to 15 on average):

| unit | median | min | max | coefficient of variation |
|---|---|---|---|---|
| ms per request sent (A + B) | 3.539 | 3.210 | 3.833 | 4.9 % |
| ms per tenant A request | 6.70 | 6.09 | 7.26 | 4.8 % |
| s per attacked endpoint | 52.5 | 47.5 | 63.8 | 7.1 % |

Per request is the steadiest and does not move with size: p13's merge (395 endpoints) read 3.364 ms per
request, under the median, while its seconds per endpoint (63.8) was the window's highest, because each new
endpoint brings more requests (its lists, values and writes) than the average old one. Tenant B's requests
are counted because the shares pay for them too (B's preparation and activity run for the whole share).

### Why gates-rest and self-http are counted at the test hosts

Their classes run in one process each, four collections at a time (`maxParallelThreads` 4), so no class's
processor time can be told apart from another's. Counting the requests every test host serves
(`VerifyWork.RequestServed()`, called in `RequestInputRecorder.StartupFilter`, the first middleware every
test host installs) gives each group one unit that grows with what it attacks: the G2 grant matrix alone is
permissions x permissioned endpoints x carriers requests, which grows faster than the endpoint count when a
piece adds both (p13: gates-rest 17.7 s per endpoint before, 21.0 s after). The matrices' own cells are
recorded too (`g2.grantMatrixCells`, `g2.denyMatrixCells`) and printed per cell, report only: the group's
time is not the matrices' alone. Splitting G2 into a group of its own would give a clean per-cell figure
but costs another test process with its own seeding and PostgreSQL server; it is left as an option.

The counter and the work files live in Erp.Testing, outside every product assembly the process-state gates
walk (`G1ProcessStateTests.ProductAssemblies` starts from `Program` and Erp.Testing is not referenced by
it), and change no request or answer. Inside `./erp verify` each group's `dotnet test` gets
`ERP_VERIFY_GROUP=<name>` and `ERP_VERIFY_WORK_DIR=/out/verify-work`; each process writes
`work-<group>-<pid>.json` (whole, written beside and moved over) when an environment is disposed and when
the process ends. Outside the verify nothing is written. The group name also labels the group's test
PostgreSQL server (`erp.verify.group`), and `own_containers_summary` adds `group-db <group> <s> <n>` lines.

No history exists yet for the two served-request lines: the integrator's runs are their first readings.

## 2. Spread of the other lines (same 16 runs)

| line | median | min | max | CV |
|---|---|---|---|---|
| `g1HttpMsPerRequest` | 3.539 ms | 3.210 | 3.833 | 4.9 % |
| `g1NonInterferenceMsPerRequest` | 5.687 ms | 4.992 | 6.506 | 6.4 % |
| `gateOtherGroupsSeconds` | 1,262 s | 1,182 | 1,392 | 5.3 % |
| `dotnetBuildAndModuleTestsSecondsPerTest` | 0.960 s | 0.816 | 1.095 | 6.9 % |
| `webSecondsPerTest` | 2.257 s | 2.054 | 2.485 | 5.8 % (15 runs with the whole web stage) |
| `e2eSecondsPerTest` | 4.971 s | 2.987 | 5.790 | 18.0 % (two clusters: about 3.0 to 3.6 in 5 runs, 4.6 to 5.8 in the rest) |
| `timingSeconds` | 109 s | 101 | 129 | 7.3 % (9 runs) |

(`cpu-group-projects` alone ranged from 21 to 467 s: `times` misses the module tests' MSBuild nodes,
which are not the group's children, while the stage's cgroup counts them; so the module tests are judged
from the stage total minus the gate groups, 788 to 1,091 s, never from `cpu-group-projects`.)

Measured with `node build/ratchet-check.mjs` on each kept folder (`build/efficiency.mjs` is what it uses).

## 3. Proposed tolerances and starting values (the lead and the owner set them)

Round 28's layout (six heavy groups at once, three web tracks) runs about twice as much at once, and by
round 28's measurement every processor second then does 15 to 30 % less work; the medians above are from
the three-group layout. So the starting values should come from the integrator's own alone runs of the
layout in use, the way #68 takes the lower of two:

    maximum = (the lower of the two alone runs' readings) x (1 + tolerance), rounded up

| line | tolerance | why | for orientation: three-group layout, median x (1 + tolerance) |
|---|---|---|---|
| `g1HttpMsPerRequest` | 15 % | about 3 CV; the window's highest was 8 % over its median | 4.1 |
| `g1NonInterferenceMsPerRequest` | 20 % | CV 6.4 %, highest 14 % over the median | 6.9 |
| `gatesRestMsPerRequest` | 20 % | no history yet; G2 matrices grow by permissions x endpoints | from the runs |
| `selfHttpMsPerRequest` | 20 % | no history yet (per endpoint it had CV 5.2 %) | from the runs |
| `gateOtherGroupsSeconds` | 20 % | CV 5.3 %; absolute, a new gate group adds to it | 1,520 |
| `dotnetBuildAndModuleTestsSecondsPerTest` | 25 % | CV 6.9 %, highest 14 % over the median; the build grows with code | 1.20 |
| `webSecondsPerTest` | 20 % | CV 5.8 % | 2.71 |
| `e2eSecondsPerTest` | 30 % | CV 18 % in two clusters not yet explained | 6.5 |
| `timingSeconds` | 30 % | CV 7.3 % but few runs | 142 |

A tolerance under about three coefficients of variation would fail runs that are only noisy; one much
wider would let a real slowdown through. A change that makes one endpoint 2x dearer in a share of 100
endpoints moves `g1HttpMsPerRequest` by about 1 %, which no tolerance can see: that is what the request
cost ceilings (`RequestCostTests`) and the gates' slowest-request lists are for. These lines catch a
change that makes the attack's average request dearer (a lookup added to every request, a slower driver
setting, a gate that sends more work per request), and they keep catching it however many endpoints
later pieces add.

Contention still moves every line (round 28, section 5): a second verify beside an integrator's would
raise them by 30 to 60 %. The lines are for alone runs, as verify.cpuSeconds is (#22).

## 4. Which lines judge, which report

- Judged (once its maximum is set): the nine `verify.efficiency.*` lines.
- Judged now: `verify.cpuSeconds` (until the owner names it in `reportOnly`), every count minimum, the
  quiet wall time.
- Report only: the per-share, per-endpoint, per-cell and per-group figures, the test PostgreSQL time by
  group, the machine's and the other runs' processor time, memory, the contention probe.

## 5. Processor time this round adds

The personal address check (three tests in gates-rest: 22 users, 85 GET requests, about 10 s on this
machine). Six tests in gates-rest (one sign-in and three requests on the gate fixture, the rest in memory: under
2 s), one interlocked increment per request served (about 10 million in a verify: well under a second), a
small file written per disposed environment, thirteen build tests (about 2 s with their bash spawns),
nothing in the timed stages. No test, gate or attack was removed or narrowed; no endpoint is attacked less.

## 6. Gate backlog row 31: a field-level read check (G2PersonalAddressTests)

Row 31 (critic p07 round 10, plant P11): `/api/audit/actors` with `var mayReadEmails = true;` gave every
person's sign-in address to a caller holding `audit.log.read` without `identity.users.read`, and all 116
quick gate tests passed. An endpoint's one permission decides whether it answers; nothing judged what the
answer holds.

New: `tests/Erp.Gates.Tests/G2/G2PersonalAddressTests.cs`. For every permission of the catalogue that opens
a GET endpoint a caller can name without a record id (lists, pickers, summaries, the session: 85 endpoints
under 22 permissions at this commit), a user of tenant A holding exactly that permission reads each of
them; an answer (JSON or a file, any letter case, the at sign also as `\u0040` or `%40`) that holds the
address of any account but the caller's own fails, unless the permission is reviewed in
`tests/Gates/personal-address-readers.txt`. A reviewed permission that no longer shows an address fails
too (a stale line). Ratchet minimums: `g2.personalAddressPermissions` 22, `g2.personalAddressEndpoints` 85,
`g2.personalAddressesKnown` 60.

- P11 planted again on this branch (AuditEndpoints.cs line 141): the gate fails with "GET
  /api/audit/actors answers 10 other people's addresses (for example abdullah.aldhaheri.19@alpha.example)
  to a caller holding only audit.log.read"; unplanted it passes.
- Self-test: `PersonalAddressPlantModule` (a planted endpoint under `identity.roles.read` answering
  people with their addresses while switched on) is reported; reviewed it passes and the review is seen as
  used; in upper case it is still reported; off (names only) it passes.
- Found on the real product: `GET /api/tenancy/access` and its printable list
  (`/api/reports/lists/tenancy.access`) answer 30 people's addresses to a holder of `tenancy.access.read`
  alone. Company access lists each grant with its person, so the line is reviewed with that reason, and
  routed to p02-tenancy to decide whether the address should need `identity.users.read`, as the audit
  module's people picker does.

Not covered yet (a later round): endpoints with a route value (a record's own screen), documented query
values, and data guarded by other permissions than people's addresses (the report-data machinery of
`G2ReportDataTests` judges that for reports and printable lists only).

## 7. Gate backlog, other rows

Rows 3, 13, 15, 17, 28, 29 and 33 are covered by gates already on the branch (round 28's record,
section 8) and wait for the lead. Row 31 is closed by section 6.
