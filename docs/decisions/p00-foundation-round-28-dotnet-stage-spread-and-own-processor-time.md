# p00-foundation round 28: the verify spread over the 32-thread machine, and the run's own processor time

Round 28 (wave serial-31-early, a build-only run). The lead's note for this round asked, under owner
decision #83 (2026-12-10, which also approves a fourth and further dotnet test groups):

1. spread the dotnet stage's test groups over the 32 threads, balanced by measured cost, aiming at a
   dotnet stage of about 3,000 to 3,500 s, keeping the partition check and every test, assertion and gate;
2. measure the verify's own processor time from its own processes and containers, so that another run on
   the machine does not change it, and say how much contention can still move it.

The ratchet maximums are the owner's and were not changed. No full `./erp verify` and no alone slot were
used (owner decision #41; serial-30's integrations hold them): the serial-31 integrator's alone run is the
first full run and the measurement.

The r26 critic's biggest gap (the first sign-in's set-up step in English for an Arabic owner) was already
closed in round 27 (4561a43f: the 409 names the account's language and the screen switches to it, with
SignInPage and UserLifecycle tests); this round adds nothing there.

## 1. Where the time went (p00 r27's two alone runs of 2026-12-10, merge 9b9c9347)

| | run 1 (.verify-failed/20261210T125658Z) | run 2 (…T145156Z) |
|---|---|---|
| verify wall | 6,557 s | 6,883 s |
| dotnet stage | 5,343 s | 5,660 s |
| web stage | 5,067 s | 5,221 s |
| e2e stage (ends) | 6,317 s | 6,641 s |
| processor time (judged) | 31,766 s | 34,536 s |
| machine's busy time / "other work" | 67,638 s / 53.0 % | 73,663 s / 53.1 % |
| load during the dotnet stage | about 15 of 32, peaks 32 | about 15, peaks 34 |

The dotnet groups (start and end in seconds from the first group, run 2; run 1 within 10 %):

| group | start | end | wall | processor s |
|---|---|---|---|---|
| http-0 | 0 | 2,218 | 2,218 | 3,745 |
| http-1 | 0 | 2,518 | 2,518 | 4,804 |
| http-2 | 0 | 2,259 | 2,259 | 4,204 |
| listvolume (light lane) | 0 | 2,693 | 2,693 | 682 |
| ni-2, ni-0, ni-1 (light lane) | 0 | 997 | | 679 |
| http-3 (waited for a place) | 2,219 | 5,561 | 3,342 | 4,616 |
| gates-rest | 2,260 | 4,388 | 2,128 | 5,812 |
| self-http | 2,519 | 4,059 | 1,540 | 3,593 |
| self-company, self-noninterference, projects | 4,059 to 4,532 | 4,709 | | 881 |
| judges | 5,562 | 5,585 | | 18 |

Two things made the stage 5,600 s: the fourth HTTP share was the heaviest by far (3,342 s against 2,218 to
2,518) and, with at most three heavy groups at once, it could only start when the first share ended.

The web stage (5,067 to 5,221 s) was almost as long as the dotnet stage: its parts ran one after another
(vitest 117 s; the six web plant self-tests; the web build; the build/ tests 15 s; the comparison harness's
unit tests 1,602 s at one file at a time; the 167 instrument mutations). Shortening only the dotnet stage
would have left the verify bounded by the web stage at about 5,300 s.

## 2. The HTTP shares dealt by what they cost now

The shares are cut by `AttackShard.For`: families of endpoints, heaviest first, to the lightest share,
weighed by `MeasuredFamilySeconds` (tenant A's request seconds per family) plus 25 s per write endpoint.
The table was from round 25 (2026-12-03/04). Since then the audit log answers fast (p07) and other families
grew, so the fourth share got identity users (611 s), the numbering report (597 s, was 240), companies,
jobs, roles, currencies, branches and 54 write endpoints: 5,094 to 5,610 s of tenant A's request time
against 2,416 to 4,859 s in the others.

Fit on the eight shares of the two runs (S = tenant A's request seconds of the share, W = its write
endpoints, a0 and a1 the two audit families' request seconds):

    wall ≈ 300 s + 0.48 S + 7 W + 0.82 a0 + 0.38 a1      (each of the 8 shares within 70 s)

The audit log's list answers walk about 700,000 rows one request at a time, so they cost 1.7 times their
request seconds in wall time; the audit log report's requests overlap, 0.78 times. The table now holds the
mean of the two runs for every family at or above 60 s (65 families; the two audit families at their
wall-time weight: 1,941 and 2,240), and keeps p15's seven integration families from round 25 so they are
dealt by measure when p15 lands. `HttpAttackShardTests` now wants at least 60 measured families (was 40).

Dealt the way `For` deals (write counts from tests/Gates/endpoint-permissions and 3 per list view family),
the model predicts 2,442 to 2,563 s for the four shares (the other fit, without a fixed part: 2,465 to
2,526 s), against 2,218 to 3,342 s before.

**Why still four shares, not more.** (a) The longest group after the rebalance is G1ListVolumeTests
(2,517 to 2,693 s, a single test after a 436 s fixture), not a share: more shares do not shorten the stage
below it. (b) Each share pays a fixed part: its own environment and seeding, and tenant B's preparation
(about 204,000 to 221,000 tenant B requests before tenant A's first phase in every share, then tenant B's
activity for as long as the share runs). Five shares were predicted at 1,921 to 2,089 s each and six at
1,554 to 1,830 s, but each extra share adds that fixed processor time (estimated 500 to 1,000 s). With
listvolume as the floor, four balanced shares are the cheapest layout that meets the aim. The non-
interference shares (ni-2, ni-0, ni-1: 997 s together, in their light lane) are nowhere near the floor
and stay three.

## 3. Six heavy groups at once (`ERP_VERIFY_TEST_GROUPS`, default 3 -> 6)

With six places the four shares, gates-rest and self-http all start at once; self-company,
self-noninterference and projects follow in the places self-http (about 1,400 s) and gates-rest (about
2,100 s) leave. The light lanes stay as they were (listvolume alone; ni-2, ni-0, ni-1). That is eight test
processes and eight PostgreSQL containers at once (was five and five).

Expected dotnet stage: build and listing about 80 s, then the longest of listvolume (2,500 to 2,700 s) and
the shares (about 2,450 to 2,560 s), each stretched 5 to 15 % by the higher load (section 6), then the
judges (25 s): **about 2,900 to 3,250 s**, against 5,343 to 5,660 s.

Memory: round 25 measured an HTTP share's test process at about 7 GB, round 20 the whole stage at 22 GB.
Eight processes are at most about 45 to 55 GB with their databases, under the 80 GB WSL has (72 GB
available at the time of writing with the Odoo rig up). The run now records it (section 5).

`ERP_VERIFY_TEST_GROUPS=3` gives round 25's concurrency back (the rebalanced shares still help: the fourth
share is no longer the heavy one, but it still waits for a place).

## 4. The web stage in three tracks (`ERP_VERIFY_WEB_TRACKS`, default 3)

After the type-check, the string gate, the wait for the builds (round 24's guard for the timed tests,
unchanged) and vitest, the rest runs as three tracks side by side, each in its own log printed whole when
all three are over; a failed track fails the stage and is named:

- plants: the six web plant self-tests (each in a scratch copy of web/, `mkdtemp`), the web build, then the
  build/ tests (build-junit.xml);
- harness: the comparison harness's unit tests (still one file at a time; compare-junit.xml);
- mutations: the 167 instrument mutations (`scripts/mutations.mjs` copies the harness to its own scratch
  folder; p01's script is unchanged).

The harness's `npm ci` runs once before the tracks. A new build test checks that the stage runs every
`web/scripts/*plant-self-test.mjs`, the mutations and both test reports, in tracks it waits for, and that a
failed track fails the stage (dropping one plant script from the stage fails it: checked by hand).
`ERP_VERIFY_WEB_TRACKS=1` runs the tracks one after another as before.

Expected web stage: about 300 s before the tracks, then the longest track. Its parts were never timed one
by one (no timestamps in the stage logs): from the run-2 totals, the harness track is about 1,600 s and
plants plus mutations about 3,300 s together, so **about 2,000 to 2,500 s**, against 5,067 to 5,221 s. Each
stage now writes `steps-<stage>.txt` (each step's start second), so the next layout is made from times.

Expected verify wall: dotnet 2,900 to 3,250 s, then e2e (about 600 to 1,000 s with two workers), then the
timing stage (240 s): **about 3,900 to 4,500 s**, against 6,557 to 6,883 s.

## 5. The run's own processor time, memory and contention (report only)

What the judged number already is: `cpu-<stage>` is read from each stage container's own cgroup
(`build/verify-inside.sh cpu_seconds`), so no other run's process is ever counted in it. What it leaves out
is the run's other own containers: the test PostgreSQL servers (Testcontainers) and the clean stack. The
ratchet check reported them as part of "other work beside the verify", 53 % of the machine's time in r27's
alone runs.

Now:

- Every stage container carries `erp.verify.run=<run>` and `erp.verify.kind=stage` (`run_toolbox`), and
  gets `ERP_VERIFY_RUN`; `TestDatabaseServer` labels its PostgreSQL container `erp.verify.run=<run>`,
  `erp.verify.kind=test-db`; the stack's containers carry Compose's own project label.
- `sample_own_containers` (build/verify-processes.sh), started with the load sampler and ended with it,
  every 5 s (`ERP_OWN_SAMPLE_SECONDS`): each own container's `usage_usec` and `memory.current` from its
  cgroup (cgroup v2, systemd or cgroupfs driver; nothing on Docker Desktop, whose cgroups are in another
  VM), the machine's `MemAvailable`, and a contention probe.
- `own_containers_summary` writes `cpu-own-containers`; the ratchet check prints, judging nothing by it:
  the test servers' and the stack's processor time and how many, the run's own total, the other runs' and
  machine's own work without them, the peak memory of the run's own containers together and the lowest
  available memory, and the probe's fastest, mean and slowest reading with the stages' sampled processor
  time re-weighed to the run's quietest contention.

A container's last few seconds before it is removed (at most one 5 s interval, when a test server is
mostly idle) and the stack's image build (BuildKit, inside the engine) are not counted. The sampler itself
costs about two `docker ps` calls and a 40 ms probe every 5 s on the host, outside every stage.

### How much contention can still move the judged number

No process of another run is counted, but another run makes ours slower per instruction: the other thread
of the same core, lower clocks with more cores busy, shared caches. The same work then counts more
processor seconds. Measured on this machine on 2026-12-10 (through a verify slot, about a minute each,
python worker processes with a fixed amount of work, processor seconds per worker against one alone):

| workers at once | plain arithmetic | dictionary work (cache-heavy) |
|---|---|---|
| 4 | 1.06x | |
| 8 | 1.17x | 2.00x |
| 16 | 1.38x | 1.93x |
| 24 | | 2.38x |
| 32 | 2.01x | 3.35x |

(The machine was at load 1 to 11 during these; the second column ran while an integrator's pre-check
stack was starting.) So:

- the judged number of one run moves with that run's own concurrency: going from about 15 busy threads
  (three heavy groups) to about 26 (six) makes each processor second do less, by an estimated 15 to 30 %
  for this work (section 6);
- a second verify beside it (two integrations at once, not approved) would push the machine past its 32
  threads and could raise each run's number by 30 to 60 %; cgroup accounting cannot remove that. The
  contention probe gives each run a rough correction (`quietest`), but it is plain arithmetic and the
  tests lean on caches more, so it under-corrects. A number that does not move with contention would need
  hardware counters (instructions retired), which WSL2 does not expose.

## 6. Processor time: expected effect, and the owner's decision it needs

The layout does no more work: the same tests, the same four shares, the same tracks. But it runs about
twice as much at once (load about 26 of 32 expected during the dotnet stage, against about 15), and by
section 5 every processor second then does less. Expected judged processor time: r27's 31,766 to 34,536 s
plus 15 to 30 % on the dotnet and web stages, **about 36,000 to 42,000 s**, against the maximum of 31,800 s
and the +2,000 s re-integration allowance (#54, #68). The integrator's rule then is not to raise and to
report. That is a decision for the owner, listed as a human gate: accept a higher maximum for the faster
layout (the wall time falls by about 2,300 to 2,900 s), judge a contention-corrected figure instead, or keep
the old concurrency (`ERP_VERIFY_TEST_GROUPS=3 ERP_VERIFY_WEB_TRACKS=1` reproduces r27's layout, with the
rebalanced shares and the new report).

The processor time this round adds as work: three build tests (under a second), the label and the
sampler (outside the stages), nothing in the dotnet stage.

## 7. How to check it in the integrator's alone run

- `dotnet.status`, `web.status`, `e2e.status`: dotnet about 2,900 to 3,250 s, web about 2,000 to 2,500 s,
  verify about 3,900 to 4,500 s.
- "heavy test groups at once: 6; light lanes beside them: 2" in the dotnet log; the trx start and end times
  of http-0 to http-3 within about 300 s of each other; listvolume the last group to end.
- The partition line: "1329 tests in 15 groups: each test in exactly one group, the group meant for it, and
  no group empty" (as checked for this round on the real listing; plus the timing tests in their stage).
- In the ratchet log: the own-containers lines (test PostgreSQL servers about as much processor time as the
  stages; "other runs' and the machine's own work" small on an alone run), the memory line (peak of the
  run's own containers, lowest available memory: should stay above about 15 GB), the contention probe.
- `steps-web.txt` and `steps-dotnet.txt` for the next layout.

## 8. Gate backlog

No open p00 row needed new gate work this round: rows 3, 13 and 15 (G2PathCaseTests with PathCaseModule's
P13, P16 and P17), 17 (ReadPermissionWrites.Check, round 22), 28 and 29 (G2PermissionTests, plants P24c and
P24b) and 33 (one group table, round 26, confirmed by the r26 critic) are covered by gates already on the
branch and wait for the lead to close them. Row 31 (a field-level read check: /api/audit/actors giving
e-mail addresses to a caller without identity.users.read) is still open; the report-data machinery of
G2ReportDataTests is the place to extend to every GET endpoint, and it is left for a later round.
