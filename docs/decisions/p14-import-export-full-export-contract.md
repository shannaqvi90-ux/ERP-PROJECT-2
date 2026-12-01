# p14 — The full tenant export is a contract every module fills

Date: 2026-12-01. Piece: p14-import-export, round 6. Status: accepted. Source: owner decision 2026-11-12 (needs-human #44), round 5 critic's biggest gap.

## Decision

- **Every table with a `tenant_id` is in exactly one of two lists, declared by the module that owns it.**
  - `module.ExportRecord(ExportRecordType)` contributes the table to the full export (kernel `Erp.Kernel.ImportExport`). For a plain
    entity it is one line: `module.ExportRecord(ExportEntities.For<MyDbContext, MyEntity>("schema.table", "schema.export.label"))`
    (every plain column is written in lower camel case, in id order, through the module's own context, so row-level security applies;
    columns to keep out are named in the call). A table that is not a `TenantEntity` writes its own `Rows` (the audit trail does:
    `audit/AuditExport.cs`, a keyset page of 5,000 by id up to the newest row at the start, so the export's own writes never extend it).
  - `module.ExportOmitted("schema.table", kind, reason)` leaves a table out. Only three kinds exist: `secret` (identity only: password
    hashes, sessions, passkeys, sign-in counters), `derived` (rebuilt by a trigger from exported rows, or the bytes of earlier exports)
    and `writtenElsewhere` (the attachments' files, written by the job through `IAttachmentExport`). The reason is a sentence.
  - No module reads another's tables: each contribution runs in the owning module through its own context; the job only iterates the
    catalog (`ModuleCatalog.ExportRecordTypes`, `ExportOmissions`). Label keys need English and Arabic text in the module's own resources.
- **Gate.** `TenantExportCoverageGateTests` (tests/Erp.Gates.Tests/Rules) reads every table with `tenant_id` from the database and fails when
  one is in neither list, when an entry names a table that does not exist, when a table is in both, when an omission has no reason or a
  `secret` omission is outside `identity.`, when a label lacks English or Arabic text, and when a contributed column name looks like a
  secret (password, secret, token, salt, credential, private). It also requires the audit trail, both numbering registers, the workspace
  record, jobs, custom values and the import history by name. Ratchet minimums: `rules.exportCoveredTables` 34, `rules.exportColumnsChecked` 100.
- **Now in the export** (added this round): `audit.entries` (the trail), `numbering.counters`, `numbering.issued_numbers`, `tenancy.tenants`,
  `tenancy.user_workplaces`, `jobs.jobs`, `jobs.job_attempts`, `jobs.schedules`, `customfields.field_values` (also kept as `custom.*` columns of
  contacts), `importexport.import_sessions`, `import_files` (details; the file bytes are binary and never written), `import_mappings`,
  `tenant_exports`. Left out with reasons: `identity.user_credentials`, `sessions`, `passkeys`, `sign_in_attempts` (secret),
  `tenancy.user_company_totals` and `importexport.export_files` (derived), `attachments.files` (written elsewhere).

## For p10 (numbering) and every later module

p10's counters and issued-number register are contributed in `NumberingModule.Register` with the two lines this round added
(`ExportEntities.For<NumberingDbContext, NumberCounter>("numbering.counters", ...)` and `...IssuedDocumentNumber>("numbering.issued_numbers", ...)`,
labels `numbering.export.counters` and `numbering.export.issuedNumbers` in its en.json and ar.json). If p10's round also adds them, keep ONE
copy of each (registering a table twice stops the host at start with "registered twice"). A new table of any module needs its line or an
omission with a reason, or the gate names it.

## Why

A tenant that leaves, or hands its records to an auditor, must take the change history and the issued-number record with it (CLAUDE.md
rule 4; the round 5 critic's list). A contract that each module fills, plus a gate that reads the database, means no later piece can
add data the export silently misses.

## Cost

The audit trail is the large part (400,000 to 740,000 rows per demo workspace): written as CSV or JSON straight into the zip, which
compresses it about ten to one, inside the existing 256 MB limit. No new dependency. Test cost: one module test (about 3 s) and three
cheap gate tests (under 1 s each on the shared gate environment).

## Not changed, with reasons

- The demo's seeded "Ready" export stays: the isolation probe needs a finished export of tenant B to defend (its README carries B's mark).
