# p14 import and export, round 9: the check report in view, expired exports removed on time

Date: 2026-12-10. Piece: p14-import-export, round 9 (serial-30). Answers the round 8 critic's verdict (LOSS, commit 3c485ab2).

## 1. The result of a check or a run comes first in the import dialog

**Problem (r8 biggest gap).** After "Check only" the result notice, the problem list and the error-file link were rendered after
the column mapping. With an 11-column file at 1440x900 the notice started below the dialog body's visible area, and in Arabic
nothing visible changed. Focus went to "Import N rows", so Enter could import past a report nobody saw.

**Choice.**
- The result (`[data-testid=import-report]`, a `<section>` labelled by its first notice) is rendered directly under the file line,
  before the mapping. It holds, in order: the result line (checked / imported / refused), the duplicates line, one sentence
  saying what to do next, the "Download the error file" button, then the problem table in a box of its own (`max-block-size:
  12rem`, scrolls, keyboard-focusable) so a long list never pushes the result or the error file out of view.
- Once a check or a run has a result, the column mapping folds into a `<details>` whose summary says how many columns there are.
  One key (Enter or Space on the summary) opens it again. A mapping change returns the session to "uploaded", which opens it again.
- Announcement: a visually hidden `role=status aria-live=polite aria-atomic=true` region (`import-announce`) is mounted as soon as a
  file is open, so the screen reader reads each new result once, whatever has the focus.
- Focus: a result with problems (rows failed, or the run refused) takes the focus itself (`tabIndex=-1`) and is scrolled to the top
  of the body; Enter there does nothing, and Tab reaches the error file first. A clean check leaves the focus on "Import N rows"
  (the result line, now saying "Every row can be imported.", is at the top). A finished run focuses Close, as before.
- Considered and rejected: only scrolling the notice into view under the mapping (the problem table and the error file are still
  below it at 1366x768, and a mapping change scrolls it away again); a separate step page (one more key for every import, a
  regression on the import-5000 comparison).

**Tests.** Web unit tests (ImportDialog.test.tsx): order (report before mapping), mapping folded, focus on the report, live region text,
the error file as the first stop, in English and Arabic; a clean check keeps Import focused; a refused run focuses the report.
Playwright (importexport.spec.ts), at 1366x768 in English and in Arabic with an 11-column file and one bad row: by keyboard
(Shift+Tab to Check only, Enter) the result line, the first problem row and the error file are inside the dialog body's visible
box, the report has the focus, the live region says "1 row has problems" (Arabic: "صف واحد به مشكلات"), Enter on the report writes
nothing, Tab reaches the error file, and the accessibility check passes.

## 2. The mapping and duplicate choices use the product's drop-down (p18)

The import mapping's per-column field and the duplicate choice were native `<select>`s (r8 design note). They now use the kernel
`SearchSelect` (type to narrow, Up/Down, Enter, Alt+Down, both languages, right to left). Its hidden native select keeps the same
value, so existing tests and assistive tools that read a select still work. The export screen's format already used it.

## 3. Expired full exports leave the store on their own

**Problem (r8).** `TenantExports.ForgetAsync` (delete the zips of expired exports) ran only when a new export was started; a 76 MB zip
holding the whole workspace stayed on the exports volume for good if nobody started another.

**Choice.** Every export that succeeds queues, in the same unit of work, a job `importexport.forgetExports` with `RunAt` = its expiry
plus one minute (`ForgetExportsJobHandler`). The job runs in the export's workspace (row-level security as system work, no person's
permission: `RunPermission` null, module work only) and calls `ForgetAsync`, which marks expired exports, deletes their zips and drops
records beyond the 20 kept. Starting a new export still forgets too. Considered: a schedule row per workspace (the jobs module's
schedules are per tenant and created by people; seeding one per tenant would write another module's table); a process-wide timer
(runs outside a workspace's unit of work, which the G1 process-state gates rightly forbid).

The queued job is visible on the Background jobs screen as waiting until the expiry; that is honest (it says when the file goes).

**Test.** TenantExportTests.An_expired_export_s_zip_leaves_the_store_on_its_own_without_another_export_being_started: the finished export
queued the job for just after its expiry; with the expiry and the job's time moved into the past and no new export started, running
the due jobs removes the zip from the store, the export reads "expired", its file row is gone, the job succeeded and the number of
exports is unchanged.

## 4. Smaller findings

- Progress line of the full export: "Writing audit.entries (1 of 29)" (and the Arabic line with the same table code) now names the kind
  of record in each language from its label (`strings.Get(type.LabelKey, "en"|"ar")`), as the manifest already did.
- A problem of a field the file does not map, but which one of the kind's "one of these is required" fields fills (a contact's English
  name filled from a column "Company Name" mapped to Name), is reported under that mapped field (`ImportEngine.ColumnFieldOf`), so the
  screen and the error file name the file's own column, never "Name (English)". Generic, in the engine, for every registered kind.
  The existing test's loose `nameEn or nameAr` check became an exact `name`; a new test checks the error file's line.
- `importexport.export_files` audit kind: its read permission is `importexport.exports.read` (as `tenant_exports`), not `audit.log.read`.
  Import sessions, import files and mappings keep `audit.log.read`: they belong to whichever kind of record the file fills (contacts
  today), whose permission differs per kind, and an audit kind takes one permission.

## Odoo comparison

Both tasks were strict wins in round 8 (import-5000: 5 steps against 7; export-filtered-list: 6 steps, 0 keys against 9 steps, 11
keys). Nothing in this round adds a step to either: the import-5000 path clicks Import right after the mapping appears and never
sees the report or the folded mapping. No tie to record.

## Processor time

Added: two .NET integration tests in the ImportExport module (one export and one small import each, a few seconds), four web unit tests
(well under a second), two Playwright tests (about 1.2 s each). One extra job row per finished export. No gate cost change (no
new endpoint, table or list).
