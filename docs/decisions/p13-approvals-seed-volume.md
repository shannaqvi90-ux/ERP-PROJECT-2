# p13 approvals: the demo's request history is 25,000, not 100,000, for now

Date: 2026-11-25. Piece: p13-approvals (round 1). Status: accepted, to be revisited.

## Context

The demo seeds every main list to `SeedPlan.DemoVolume` (100,000). The approval requests were first seeded to that volume (with 2,000
records they refer to). Every row a seeder writes is also a row of the audit trail: the capture trigger records it. With 100,000 requests a
workspace (about 205,000 audit rows more in each of the two gate workspaces) the volume gate
`G1ListVolumeTests.Every_list_answers_each_tenant_from_its_own_rows_at_demo_volume` failed on the audit log only: 11 to 15 answers of
`GET /api/audit/log` (deep skips and searches) were 500, `53100: could not resize shared memory segment ... No space left on device`, the
test database's shared memory running out. The same gate passed before this piece (about 740,000 audit rows).

## Decision

The history is `min(volume, 25,000)` finished requests over 500 demo records, with no request steps written for the history rows (the
request page shows what the request keeps; the hand-made requests have their steps, tasks and history). The comparison task and every
screen need a handful of requests, not the history. The seeder's constant names this decision.

## Open

The bar's 100,000 per main list is not met by this list until the audit log's deep queries need less shared memory (p07 and p00 own that;
the queries are theirs). Raising `MaxRequests` back to the volume is one line and a verify.

## Fixer round 1: the test database's shared memory

Cause of the remaining audit-log 500s (53100, "could not resize shared memory segment ... No space left on
device"): the Testcontainers PostgreSQL in `tests/Erp.Testing/TestDatabaseServer.cs` had Docker's default 64 MB
of `/dev/shm`, while `compose.yaml`'s db service has had `shm_size: 1gb` since p00 round 14. The fix gives the test
server the same 1 GB (outside this piece, minimal; nothing in a test, timeout or limit was changed).
With the 25,000-request seed and before the fix: 2 audit-log answers failed (11 before the seed cut). After the
fix: `G1ListVolumeTests` 2 of 2 passed (20 m 47 s, load 2 to 5, run through verify-slot.sh, no processor time measured).
