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
