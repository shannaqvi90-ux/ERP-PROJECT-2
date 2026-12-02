# p11 round 4: files on every kind of record

Date: 2026-12-01. Status: accepted. Source: the round 3 verdict (e63bb601, BLOCKED: files only on contacts) and the lead's note.

## Decision

- **One registration per kind, one line.** A module gives files to its records with
  `module.AttachmentRecord(AttachmentEntities.For<TContext, TEntity, TKey>(table, labelKey, readPermission, writePermission, listPath, seedOrder))`.
  `AttachmentEntities.For` (kernel, `Erp.Kernel.Attachments`) writes the record-exists check and the first-records lookup through the
  module's own DbContext, so row-level security and the company scope apply as to the record itself. The contacts module keeps its
  hand-written registration (same shape).
- **Kinds registered in this round:** `tenancy.companies`, `tenancy.branches`, `identity.users`, `identity.roles`, `currency.currencies`,
  `numbering.sequences` (and `contacts.contacts`). Each answers its own read and update permission (`<kind>.read`, `<kind>.update`).
  Not registered: exchange rates (rows by the thousand; a rate is not a document's subject), jobs and schedules (system records),
  audit, custom field definitions, the per-user access rows. Adding one later is one line plus the web line below.
- **The record form needs no prop.** Every `RecordForm` already names its record (`record={{ type, id }}`, p07) and the attachments
  module's record-panel extension draws the paperclip, the names under the heading, the files panel and the history entry for any type in
  `attachmentKinds` (web/src/modules/attachments/RecordFiles.tsx). That table (permissions, screen) is the only web edit for a new kind;
  `AttachmentGateTests.Every_kind_of_record_with_files_is_wired_in_the_web_with_the_same_permissions_and_a_label_in_both_languages`
  fails when it drifts from the server's registrations (permissions, route equal to the audit route, label in English and Arabic).
  Rejected: serving the table from an endpoint (a new endpoint that needs a permission of its own, and the command palette's search
  entries are built when the web module loads, before any answer).
- **Routes stay one set per kind** (decision p11-attachments-record-permissions.md): the G2 map `tests/Gates/endpoint-permissions/attachments.txt`
  lists five lines per kind, the ratchet minimum `rules.attachmentChecks` goes from 5 to 35.
- **Seeding.** The seeder gives every registered kind with a `FirstIds` seeded files (contacts as before; any other kind 2 records in the demo,
  1 elsewhere, each a "Supporting document" PDF and a "Delivery note" text), so the isolation probe finds tenant B's file by name on every
  kind. A kind that registers with a list path and has no seeded record fails the probe, as it must.
- **Audit and export.** `attachments.files` rows stay private to readers of the parent kind (AuditReader). With more kinds a reader who
  holds only some kinds' read permissions takes the JSON-containment branch (the one the audit log's index does not serve); admins, who hold
  every kind, take the plain-kind branch. The full tenant export already lists every file of the workspace with its kind and record
  (`IAttachmentExport`); a test now proves files of a company and a role reach `data/attachments.csv` and `attachments/`.
- **Tests.** `EveryKindTests` (attach, list, find, download, remove, audit, wrong kind, permissions, other workspace, seeded files for each
  kind, and that the checked kinds equal the registered ones); web `RecordFiles.test.tsx` for every kind; e2e: a company.

## Cost

Seven kinds x five endpoints: 30 more endpoints for the G1 and G2 gates (small answers, no list volume). Seeding adds about 12 files per
workspace. Processor time of the gates added: expected a few minutes in G1HttpIsolationTests; not measured by the builder (decision #41).

## Round 4 integration fixes (2026-12-02)

The integrator's alone verify of r4 failed on three things; each is fixed at its cause.

- **A file's audit rows leaked across companies.** The audit rows of `attachments.files` name the record the file belongs to
  (`record_type`, `record_id`) but no company, so a reader who may read the parent kind saw the rows of company Y's company and branch
  records (the audit log, its reports, the log detail and the record history). A `company_id` column on the file table was tried and
  rejected: the table then counts as a company-owned table for the company gates (company write policies, marker uniqueness over rows
  that have a company), which a workspace-wide kind (users, roles, currencies) cannot meet. Decision: `AttachmentRecordType.IdsInCompanies`
  (kernel; set through `AttachmentEntities.For(..., company: e => e.CompanyId)` by tenancy.companies and tenancy.branches only). For a
  reader who holds such a kind's read permission in some companies only, or whose scope is not the whole workspace, `AuditReader`
  limits that kind's file rows to the ids of the records the reader may read (read through the module's own context, so row-level
  security and the company scope apply). Cost: for such a reader two small id queries per audit request (companies, branches), and a
  `record_id` extraction in the audit query only for the file kind; G1CompanyIsolationTests went from about 7 to about 10 minutes of wall
  time in the fixer's runs. Tried and rejected: hiding these rows from the log at large (G1ListVolumeTests: the log must list every
  row of the tenant for a reader who may see them all).
- **Write-set gate could not reach the new routes.** The other six kinds are listed in `tests/Gates/write-set-unexercised.txt` the way
  contacts.contacts is (12 lines), each with the reason, and `AttachmentsWriteSetTests` now sends the upload and the delete for each
  kind as a user holding exactly the kind's update permission and requires one `attachments.files` row and nothing else, and refusal of
  the read-only permission with nothing written. No gate was loosened.
- **Client isolation self-test (P9, P9-scoped).** The palette now asks one file search per kind; the fake server of
  `clientIsolation.test.tsx` answered 404 to those, so the plant never saw them answered. The fake server answers
  `GET /api/attachments/<kind>/files` with an empty match list. `node web/scripts/plant-self-test.mjs`: 13 plants, all caught.
