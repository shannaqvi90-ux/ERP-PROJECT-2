# p14 — The full export streams into the file store (round 7)

## Problem (critic, round 6)

The full tenant export built the whole zip in a `MemoryStream` in the worker and kept it as one `bytea` row in
`importexport.export_files`, capped at 256 MB (`ImportLimits.MaxExportBytes`). Attachments allow 20 MB a file, so ten scanned PDFs on
top of the demo workspace's 73 MB of records made the export fail, and its message pointed at a "staged export" that did not exist.
Owner decision #44 promises a tenant can take all of its data out.

## Decision

- **The zip streams, entry by entry, into the workspace's file store.** `TenantExportJobHandler.WriteZipAsync` writes the zip to any
  stream (it need not be seekable: `ZipArchive` writes data descriptors). The job hands it one end of an in-process
  `System.IO.Pipelines.Pipe` (4 MB pause threshold); the other end is read by `IExportFileStore.SaveAsync(tenant, stream, ...)` (p11's public
  contract: the attachments' store on a root of its own, see "Export zips stay out of the attachments' folders" below; the local volume in the demo and verify, object storage in production by
  registering another store). At most one page of records (500 rows), one attachment's copy buffer and the pipe's 4 MB are held at a
  time, whatever the workspace's size. The database row (`export_files`) keeps only the store's key, the size and the SHA-256 the
  store computed while the bytes went in.
- **No size cap.** The cap existed only because of the memory buffer and the `bytea` row. The export is now bounded by the storage
  itself: if the store runs out of room the export ends `failed` with `exportNoSpace` ("the file storage ran out of room ... ask the
  platform operator to add storage", English and Arabic), and the store removes its unfinished file. There is no plan storage limit
  in the product yet to tie a cap to; when plans get one (p17), the same check belongs at the start of the export. The "staged export"
  message is gone.
- **Tenant isolation of the file.** The key is made by the store for the session's own workspace (`{tenant}/{random id}`, never from
  client input), and the store opens a key only for the tenant it was made for; the download opens it with the session's tenant. The
  record is under row-level security as before, so another workspace gets 404 before any key is read.
- **Failure handling.** A failure on either side of the pipe stops the other (a linked cancellation): the store's own error is raised
  when the store failed first (no folder: `exportStorage`; no room: `exportNoSpace`), the job's own when it failed first, and a
  cancellation by the administrator or worker is `exportStopped`. When the row cannot be saved after the file was stored, the file is
  removed. Expired and forgotten exports remove their file from the store when the next export starts (a store error there is logged
  and does not block the new export).
- **Download streams.** `POST /tenant-exports/{id}/download` answers a `FileStreamHttpResult` from the store; an export written before
  round 7 (bytes in `content`) still downloads from the database. Exactly one of `content` and `storage_key` is set (check constraint).
- **Progress on the screen.** The job already reported progress; the records now take 0 to 50 % (one step per kind of record) and the
  attachments 50 to 98 % by bytes ("Writing attachments: 9 of 14 (180 of 280 MB)"). The export's own record changes only when the job
  ends (the job runs in one transaction), so the export screen reads the job (`GET /api/jobs/jobs/{jobId}`, for a reader holding
  `jobs.jobs.read`) and shows a progress bar, the percentage and the job's line in the reader's language, and "Being written" while it runs.
- **The demo is seeded with no export.** The seeded 150-byte "ready" export with a 10-year expiry looked real; it is now seeded only in
  the gate workspaces (so the isolation attack has a finished export of tenant B's to aim at), and stored in the file store like a real one.
- **Import files' bytes are in the export.** The generic table reader never writes binary columns, so `importexport.import_files` was
  listed without its bytes. A reader of its own (`ImportFileExport`) writes each uploaded file and its last error file as base64 text
  (`contentBase64`, `errorReportBase64`); the README says so.

## Gate (critic round 6, plant A2; gate backlog row 32)

A page of audit rows kept in a temporary file keyed by its position, not its workspace, passed every gate. `ImportExportIsolationProbe`
now writes tenant B's whole export and then tenant A's in the same process (with `WriteZipAsync`, the job's own code), each in a scope
bound to that workspace as job work and rolled back (the export only reads, so neither tenant's rows change). Every file of tenant A's
zip is handed to the gate decompressed (a deflated zip hides markers), and the probe fails when the two exports share an audit row: rows
are numbered by one sequence for every workspace, so a shared row means a kept page, whoever filled it first (this process, an earlier
test, or another process on the host). A module test does the same through the API and also checks that every audit row of the
workspace is in its file. Both caught plant A2 in this round (re-created locally, cache filled first by either tenant or left over
from an earlier run). The probe's tenant binding is reviewed in `tests/Gates/tenant-bypass-sources.txt` (gate code only).

## Export zips stay out of the attachments' folders (integration fix, round 7)

The first integration of round 7 (serial-28, alone verify, 2026-12-06) failed one test: p11's
`AttachmentTests.Every_file_on_the_volume_sits_in_its_own_workspaces_folder_and_belongs_to_a_row_of_that_workspace`
("files on the volume that no row of 0190a...0a names"). The export zip (the gate seeding's, and every streamed export) was saved
through `IAttachmentStore` into `{attachments root}/{tenant}/`, where every file must belong to a row of `attachments.files`; a zip
has no such row, so to p11 it is an orphan (and any orphan sweep would delete live exports).

- `Erp.Modules.Attachments.Contracts` gains `IExportFileStore` (save, open, delete; the same tenant guarantees as `IAttachmentStore`).
  The attachments module implements it with the same `LocalAttachmentStore` code on its own root: setting `Erp:Exports:Root`, by
  default the attachments root's name with `-exports` after it (a sibling, never inside it: p11 also requires every file under its
  root to be `{tenant}/{id}`). No new file-system code: `AttachmentGateTests`' store checks still cover every path built.
- Compose gives setup, app and worker an `exports-data` volume at `/data/exports` (`Erp__Exports__Root`); the image creates it owned
  by the application user. Checked on a stack of this tree: the importexport e2e spec's full export landed in `/data/exports/{tenant}/`
  and downloaded.
- The import/export test fixtures set and remove the exports root; the broken-storage fixture spoils both roots;
  `A_finished_export_lives_in_the_file_store...` now also asserts the zip is not in the attachments' folder.
- Not chosen: recording blob owners in p11's contract (widens p11's invariant and its check for a file that is not an attachment), or
  keeping the gate's seeded zip in the database (hides only the seeded case; real exports would still break the rule).

Fixer runs (through verify-slot, load 3 to 4): Erp.Modules.Attachments.Tests 103/103; Erp.Modules.ImportExport.Tests 53/53 (about
59 s processor time); Erp.Gates.Tests filtered to the source, allowlist, attachment, audit, licence, module-boundary, every WriteSet
class and G1ImportExportAttackTests, 134/134 (about 752 s processor time); importexport.spec.ts 5/5 on a stack of this tree. The fix
adds no measurable processor time to a verify.

## Cost

Processor time added to a verify: one module test class (the >256 MB test uploads 14 × 20 MB and exports about 300 MB; about 10 s
on this machine), four module tests of a few seconds each, and two small full exports inside the import/export probe (gate data:
well under a second each). No new dependency (`System.IO.Pipelines` is part of ASP.NET Core).

## Known limits

- The job still runs in one database transaction (as before), so a very large export holds that transaction for its whole run.
- The browser saves the download through a blob; Chromium keeps a large blob on disk, but a multi-gigabyte export is better fetched
  through the API (`POST .../download` streams).
- Zip64 is written by .NET when an entry or the archive passes 4 GB.

## Round 8: re-integration after the ratchet count mistake

Round 7's integrator alone run (kept in `.verify-failed/20261206T052131Z-4179874`, 28,811 s processor time, every test passing)
failed only `suite.dotnetTests: 1316 passed, ratchet minimum 1333`. The 1333 was 1236 + 47 (integration branch, p11 r5) + 50
(p14, e30b021c): both raises mostly caught the minimum up to the tests the two sides share, so they were counted twice; no run
ever reached it and no test is missing. Round 8 merges the moved integration branch (a08f3538: p00 r25, p11 r5, p16 r4, p17 r2,
p18 r8) and sets each suite count to what this merged tree runs, never below the integration branch's own minimum:

| Count | integration | p14 r7 | round 7 run | merged tree (round 8) |
|---|---|---|---|---|
| suite.dotnetTests | 1287 | 1333 | 1316 | 1321 (1309 listed with `Load!=Timing` by build/list-tests.sh, plus 12 `Load=Timing`) |
| suite.webUnitTests | 837 | 842 | 842 | 848 (vitest run, all passed) |
| suite.e2eTests | 197 | 197 | 199 | 202 (`playwright test --list`; p18 r8's design.spec adds 3) |

Compare (510) and build (22) test files are unchanged by the merge. No p14 code changed in round 8. Fixer runs (verify-slot,
load 2 to 11): Erp.Modules.ImportExport.Tests 54/54; Erp.Gates.Tests filtered to the source and allowlist gates, client state,
audit, the import/export write set and attack classes and XLSX cells, 51/51; web unit tests 848/848; importexport.spec.ts 5/5 on
a stack of this tree.
