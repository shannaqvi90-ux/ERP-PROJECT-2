# Plan: using a Ryzen 9 9950X fully (16 cores, 32 threads)

Written by the lead on 2026-12-05. The owner will buy a Ryzen 9 9950X and asked for the best way to use
the processor and the RAM fully. Nothing here changes before the owner approves each step marked
**(owner)**. Integration stays one at a time, and no test is removed, skipped or weakened (rule 9).

## Starting point (measured, 7700X: 8 cores, 16 threads, WSL 64 GB)

- One alone `./erp verify` takes about 2 h 20 min after #70 (A+B+C), down from about 2 h 52 min.
- The machine is about 7 of 16 threads busy on average. 60 % of the CPU goes to the PostgreSQL
  containers the tests start, which verify.cpuSeconds does not count.
- The dotnet stage runs 3 heavy groups at once (#53), with the light groups in their own lanes. G1 HTTP
  shares take 44 to 64 min each. listvolume is one long test of about 57 min. Playwright uses 1 worker and
  waits for the dotnet stage.
- Integrations and critics each run alone (#35, #65), so a serial of 8 pieces takes 2 to 3 days. About
  24 h of that is critics, one after another.

## Before the swap

1. Buy the 9950X and a cooler rated for 170 W or more (a 360 mm AIO or a large dual-tower air cooler).
   The board (ASUS TUF X670E-PLUS, BIOS 4005) already supports the 9000 series. No new RAM is needed.
2. The owner tells the lead before the swap. The lead stops the loop cleanly between serials and records it.
3. Swap. Windows: AMD chipset driver. Check temperatures under load (below about 90 °C).

## Phase 0: baseline on the new processor (about half a day)

- `.wslconfig`: `processors=32`. Memory 64 GB to **80 GB**, leaving about 16 GB for Windows. **(owner)**
- Run two alone verifies with today's settings and record wall time, processor time and memory peak.
- verify.cpuSeconds goes down on faster cores. Record the new figure. Only lower maximums need no
  approval. Any raise follows #34, #54 and #68.

## Phase 1: one verify uses the whole machine ("wide" mode)

All of this is p00's work, verified as #70 was: two alone runs before and after, numbers in docs/decisions/.

| Change | Now | Target | Expected effect |
| --- | --- | --- | --- |
| Heavy dotnet groups at once | 3 (#53) | 5 to 6 **(owner, changes #53)** | dotnet stage about -35 % |
| G1 HTTP shares | 4 × 44-64 min | 8, balanced by measured cost, partition check kept | longest group about 25-30 min |
| listvolume | one test of about 57 min | split per list, every list still at demo volume | the tail goes away |
| Light lanes (C) | 2 lanes | 3 to 4 lanes | fits the extra threads |
| PostgreSQL per group | tmpfs, template clone | unchanged; memory per group measured | stays within 80 GB |

Expected: one verify about 1 h 15 min to 1 h 30 min (from about 2 h 20 min). Processor time counted
rises with more groups at once (#53 measured +41 % for 4 groups on the 7700X), so the maximum is
re-measured under #68 **(owner)**.

## Phase 2: two verifies at once, each on its own half ("lanes")

- verify-slot.sh gets two **CPU lanes** in place of two slots: lane A on threads 0-15 and lane B on 16-31.
  The lanes use `taskset` for the stage processes and `docker --cpuset-cpus` for the containers, so one
  verify never steals the other's cores. Each lane also gets a memory cap.
- Integration (always one at a time): it runs **wide**, using both lanes, when nothing else runs.
- Critics: **two critics at once**, one per lane **(owner, changes #65)**. A third verify is not allowed:
  80 GB is about the limit, and at 3 the timing-sensitive tests return.
- Odoo comparisons: the decision rests on steps and modelled seconds, which load does not change. Machine
  seconds are taken in the critic's own lane.
- Trial for one serial, counting false failures (flaky tests). If they rise, go back to one critic at a
  time with one command; nothing is lost.

Expected: the critic phase of a serial about halves (8 critics: about 24 h to about 10-12 h).

## Phase 3: builders and fixers

- Targeted heavy runs (G1 classes, shares): slots 2 to 4, each slot on 8 threads. Builders already run in
  parallel.
- Opus at high effort (#72) stays.

## Phase 4: trials, decided on numbers

- E: Playwright with 2 to 3 workers in its own lane (about 15 min to about 7 min). It stays off until a
  trial of 10 runs shows no new flaky test **(owner)**.

## Watching and rollback

- A watcher records memory, swap and load each minute in every serial. It alerts at more than 90 % of
  WSL memory and on any OOM kill.
- Every change is a setting (groups, lanes, workers), so going back is one line and one verify.

## Expected result

| | 7700X now | 9950X after phases 1-2 |
| --- | --- | --- |
| One verify | about 2 h 20 min | about 1 h 15 min to 1 h 30 min |
| Critics of a serial of 8 | about 24 h | about 10-12 h |
| Serial of 8 pieces | 2 to 3 days | about 1 to 1.5 days |

## Owner approvals this plan needs

1. `.wslconfig` memory 80 GB (Phase 0).
2. #53: 5 to 6 heavy groups at once, and the processor-time maximum re-measured (Phase 1).
3. #65: two critics at once on separate CPU lanes (Phase 2).
4. E: Playwright workers, after a trial (Phase 4).
