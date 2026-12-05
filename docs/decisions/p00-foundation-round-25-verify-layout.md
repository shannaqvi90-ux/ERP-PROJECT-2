# p00 round 25: verify stage layout A+B+C, G1 cost of new endpoints, product keys, file caches

Date: 2026-12-05. Piece: p00-foundation. Status: accepted (builder); the after-measurement is the integrator's.
Routed by the lead (serial-28) under owner decision #70 (needs-human row 70: A + B + C; D and E not approved).
No test, gate, attack, control, time limit or ratchet minimum was weakened, skipped, deleted or lengthened; one
ratchet minimum was raised (`g1.outsideProcessPlantsCaught` 33 to 37). `gauntlet/tools/` and every ratchet maximum
are unchanged.

## 1. Verify stage layout (owner decision #70)

### Before: measured alone runs of the integration branch

| Run (alone, integrator) | Tree | Wall | Processor time | dotnet stage |
|---|---|---|---|---|
| p16 r3 integration, 2026-12-02 | 94a6c5fd (current branch but run-log commits) | 10,326 s | 29,010 s (dotnet 25,089) | 8,739 s |
| p17 r1 integration, 2026-12-04 | current branch + p17 r1 | (dotnet and e2e failed) | dotnet 26,029 s | 8,730 s |
| p15 r1b integration, 2026-12-03 | branch then + p15 r1 | (dotnet failed) | dotnet 31,921 s | 10,641 s |

Group walls in the p17 r1 run (`Total time` of each group's log; processor seconds from `cpu-group-*`):
http-0 41 min (2,802 s), http-1 45 (4,064), **http-2 88 (4,340)**, http-3 43 (3,241), gates-rest 31 (4,323),
self-http 26 (3,186), listvolume 39 (536), ni-2 23 (744), ni-0 21 (741), ni-1 14 (474), self-company 10 (504),
self-noninterference 7 (267), projects 4. The p15 r1b run: http 60, 68, 107, 56 min.

### A: HTTP shares by fresh measured cost

Why http-2 was long: its share held `/api/audit/log`, whose list answers alone took 2,431 s of request time (48,480
requests) in the "list answers judged against each tenant's own rows" phase (2,710 s of that share's wall time against
44 to 211 s in the others). Round 24's table had 1,660 s for the whole family, so the dealing added more families to it.

`AttackShard.MeasuredFamilySeconds` is measured again from the four shares of the p17 r1 run and the four of the p15
r1b run (mean where both have the family; the p15 run gives p15's integration families, so they are dealt by measure
when p15 lands). Only tenant A's requests count (labels `attack`, `list`, `own`): tenant B's (`GET` concurrent reads,
`tenant` probes) run in every share for as long as the share runs, so they follow a share's length, not a family.
65 families at or above 100 s (round 24: 46 at or above 180 s); the largest is `/api/audit/log` 3,539 s,
`/api/reports/lists/audit.log` 2,918 s, `/api/numbering/sequences` 950 s (p10 fixed its cost; it was 3,501 s). Dealt
as before (heaviest first to the lightest share) the table alone gives 4,748, 4,837, 4,791 and 4,788 s per share
(within 2 %). New: a measured family's write endpoints add `WritePairSeconds` (25 s) each, because the
write-after-write phase (535 to 915 s of wall time per share) is labelled by method and by the family read, not by
the family written. Every share now also prints tenant A's seconds for every family (`RequestLog.DescribeAttackerFamilies`;
the old report shows only the top 60 lines of both tenants), so the next refresh needs no guess for small families.

Unchanged: the dealing is deterministic and disjoint; `HttpAttackJudge` refuses an endpoint attacked twice or by no
share, a missing share and every ratchet minimum (the partition check). `AttackShard.GateCount` stays 4.

Expected: the audit log's share carries about one fair share; the shares should take about 45 to 55 min each in an
alone run (round 24 table: 41 to 88 min).

### B: longest first

`build/verify-inside.sh` starts the heavy groups in measured order: http-0..3 (now about equal), gates-rest 31 min,
self-http 26, self-company 10, self-noninterference 7, projects 4. The measured minutes are written beside each group
in the script. With three heavy places the four HTTP shares take the first three places and the fourth starts when one
ends, beside gates-rest and self-http.

### C: processor-light groups in lanes of their own from the start

listvolume (about 40 min for about 540 processor-seconds) and the three non-interference shares (14 to 43 min for 440
to 1,450) run from the start in `ERP_VERIFY_LIGHT_LANES` lanes (default 2: listvolume alone; ni-2, ni-0 and ni-1 one
after another, about 58 min) beside the three heavy places, which they do not count against (D, a fourth heavy group,
is not approved; the heavy cap is unchanged at `ERP_VERIFY_TEST_GROUPS`, default 3). `ERP_VERIFY_LIGHT_LANES=0` puts
them back in the heavy queue. The partition check is unchanged (same filters), and the script refuses to run if its
scheduled groups are not the partition's groups or if any group was not started. e2e still waits for the whole
dotnet stage (E not approved). Simulated with stub groups for 0, 2 and 3 lanes: every group runs once, a failing group
fails the stage.

Memory: five test processes and five PostgreSQL servers at once instead of three (the light groups' processes hold
less than an HTTP share's, which is about 7 GB).

### Modelled effect and what is not measured here

Heavy queue after A and B: about 2 x 50 min (four equal shares on three places) against 88 to 107 min of http-2 plus
the tail of listvolume and ni-* before; the light lanes end within the heavy queue. Expected dotnet stage about 115 to
125 min against 145 min (8,730 s), so 20 to 30 min less wall time per verify, plus whatever the route-probe change
(section 2) saves; processor time should fall by the route probes' share (section 2) and otherwise stay level.

Not measured by the builder: the two alone verifies after the change. During this round's build step four other
builders ran gate tests outside the slots (load 40 to 114 at 06:10 to 06:20 UTC), so an alone run then would not be a
measurement. The integrator's pre-check and alone verifies (owner decision #68 asks for two when processor time is
over the maximum) are the after-measurement; record wall, processor time, the per-group walls (`dotnet-*.log`
`Total time`) and the test count (1,288+ tests in the p17 run's listing) beside the table above.

## 2. G1 cost of new endpoints (the multiplier behind p15 r1's 44,377 s)

Measured in the p17 r1 and p15 r1b runs: in every share, tenant B's route probes (`TenantActivity.OwnPathAsync`) for
the attachment families sent 23,000 to 58,000 requests per family (six families: `/api/attachments/<kind>/files`),
770 to 2,760 s of request time per share. Cause: a route whose GET no candidate answers (a file's content route of a
kind whose records hold no file) was never cached, so every read round and every concurrent read probed every
candidate again (up to five ids of every tenant table). Each new kind of record with a files family (p11) and each new
family whose GET answers 404 for the candidates multiplied it by the number of read rounds, which itself grows with
the write endpoints (four read rounds of every GET per write endpoint).

Change: a candidate that answered 404 or 400 for a route is remembered for that route and not probed again
(`TenantActivity._unreadable`; other statuses, 5xx and 429 for instance, are probed again). The path chosen is the
same as before (an id answering 404 is not a record of that route and does not become one: ids are made with their
row, and a record this run creates is a new candidate, probed as before); every endpoint is attacked and read exactly
as often as before. The count of probes not repeated is printed with tenant B's activity line.

Proof that planted leaks are still caught: `GateSelfTests.The_HTTP_attack_catches_planted_header_route_and_body_leaks`
(the planted module's leaks on single endpoints: header, route, body, e-mail lookup) run on this tree, see the notes for
the integrator for its result.

Not changed: the write-after-write phase's read rounds (every GET by both tenants after each write endpoint's pairs)
are quadratic in the endpoint count. Reading once per family instead of once per endpoint would let one endpoint's
later write (a delete in the same family) clear what an earlier write left behind before the other tenant reads it,
so it would attack less; it was not done.

## 3. A catalogue key is not a tenant marker (p13 r1)

p13 r1's G1HttpIsolationTests reported 8,924 findings on `GET /api/notifications/preferences` with the tenant B
"marker" `identity.invitation`: a notification kind's code, the same catalogue key in every tenant, held in tenant
B's preference rows but not yet in tenant A's. Now:

* Kernel (additive): `ModuleBuilder.Catalogue(name, keys)` declares the keys of a catalogue a module ships to every
  workspace (name `<module>.<catalogue>`, keys non-blank, declared once); `ModuleCatalog.Catalogues` and
  `ModuleCatalog.ProductKeys` (declared catalogue keys, permission keys, list and report keys, audited record kinds'
  tables and label keys).
* Gate: `VictimValues.ReadAsync` reads `ProductKeys` from the running app and leaves a marker out only when it equals
  one (trimmed, any case); a value that contains a key plus anything else stays a marker, and every value is still
  sent as an attack value. The count is printed (`... product keys left out`).
* Self-tests: `ProductKeyMarkerSelfTests` (a preferences answer holding the key is not a leak, the same answer with
  tenant B's e-mail or name is caught, the keys are the running app's registrations and hold no tenant text) and
  `Erp.Kernel.Tests.ProductCatalogueTests`.

For p13: register the notification kinds with `module.Catalogue("<module>.notificationKinds", <codes>)` in the module
that owns them (one line each); then `identity.invitation` is a product key. An endpoint-level plant on the
preferences endpoint (tenant B's own text in tenant A's preferences answer) belongs with p13's endpoint.

## 4. A file-system cache (critic p14 r6, plant A2)

Plant A2 (a full export's audit page cached in `$TMP/erp-plant-audit-page-<start>.json`, keyed without the tenant, in
`AuditExport.RowsAsync`) is outside G1ProcessStateTests' scope (process memory). Re-planted the same way on this tree,
it fails two gates the critic did not run: `G1OutsideProcessStateTests.Only_reviewed_methods_keep_or_read_state_outside_the_process`
("Erp.Modules.Audit.AuditExport.RowsAsync keeps or reads state outside the process (File.Exists,
File.WriteAllTextAsync, Path.GetTempPath)") and `G1TenantSourceTests.Only_reviewed_files_...` (AuditExport.cs:38-39,
outside-process rule). The scan's self-test now plants the same shape (an async iterator caching a page in a
temporary file); ratchet `g1.outsideProcessPlantsCaught` 33 to 37. What p14's ImportExportIsolationProbe needs for the
behavioural side is in the notes for the integrator.

## Processor time this round adds

Less than before, not more: the route-probe change removes 770 to 2,760 s of request time per HTTP share (both the
product's and the gate's processor time); the new self-tests take seconds; the two light lanes start earlier but run
the same tests.

## After: the integrator's alone verifies of the merge (owner decision #70)

Merge 29b63451 (integration branch 971631d4 + piece/p00-foundation 98745f14), `ERP_VERIFY_ALONE=1`, default
`ERP_VERIFY_TEST_GROUPS=3` and `ERP_VERIFY_LIGHT_LANES=2`, nothing else heavy on the machine (load at the start 2.1,
highest 35.3 over the run's 15 s samples, which includes the verify's own test containers). Pre-check before it:
G1ClientStateTests and AuditGateTests 17 of 17 passed; the built-ours health check on a clean stack three times, 24 of
24 tasks verified each time.

| Run (alone, integrator) | Wall | Processor time | dotnet stage | Tests (dotnet / web unit / e2e / compare / build) |
|---|---|---|---|---|
| Run 1, 2026-12-05 07:30 to 09:50 UTC | 8,369 s | 28,502 s (dotnet 23,613, web 3,452, e2e 1,275, timing 162) | 6,601 s | 1,289 / 828 / 194 / 510 / 22, all passed |
| Run 2, 2026-12-05 09:51 to 12:19 UTC (same tree plus this record) | 8,865 s | 31,815 s (dotnet 26,523, web 4,189, e2e 991, timing 112) | 7,284 s | 1,289 / 828 / 194 / 510 / 22, all passed |

Run 2 passed every test; its only ratchet failure was verify.cpuSeconds (31,815 s against the maximum 29,400 s; load
0.67 at the start, highest 37.3, kept in .verify-failed/20261205T121928Z-1452570). Run 1 was under the maximum, so
under owner decision #68 nothing is raised. The two runs of the same tree differ by 3,313 s of processor time, the noise
already seen between alone runs (about 3,000 s).

Against the before table: run 1 wall 8,369 s against 10,326 s (-1,957 s, -19 %); dotnet stage 6,601 s against 8,730 to
8,739 s (-2,138 s, about -36 min); processor time 28,502 s against 29,010 s (dotnet 23,613 against 25,089 to 26,029 s).
The dotnet test count rose from 1,288 to 1,289.

Group walls in run 1 (`Total time` of each group's log; light lanes marked L):

| Group | Wall | Group | Wall |
|---|---|---|---|
| http-0 | 44.5 min | gates-rest | 37.2 min |
| http-1 | 49.7 min | self-http | 23.5 min |
| http-2 | 46.0 min | self-company | 8.2 min |
| http-3 | 63.6 min | self-noninterference | 4.6 min |
| listvolume (L, lane 1) | 57.5 min | projects | 13 projects, longest 4.0 min |
| ni-2 (L, lane 2) | 9.1 min | http-judge | 11 s |
| ni-0 (L, lane 2) | 3.7 min | ni-judge | 11 s |
| ni-1 (L, lane 2) | 4.1 min | | |

The HTTP shares now take 44 to 64 min (before 41 to 88 min in p17 r1, 56 to 107 in p15 r1b). http-3 started fourth,
when the first heavy place came free (about 44 min in), so it set the stage's end at about 108 min; the light lanes
ended inside the heavy queue. listvolume ran 57.5 min beside five other test processes (39 to 46 min before, when it
ran with fewer).

Group walls in run 2: http-0 55.4, http-1 59.7, http-2 57.7, http-3 63.6 min; gates-rest 35.4, self-http 24.8,
self-company 8.1, self-noninterference 4.8 min; listvolume (L) 66.6 min; ni-2 11.5, ni-0 4.6, ni-1 5.4 min (L). Run 2's
wall time is 8,865 s against 10,326 s before (-14 %), its dotnet stage 7,284 s against 8,739 s (-24 min).
