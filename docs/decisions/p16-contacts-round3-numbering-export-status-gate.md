# p16-contacts round 3: reference numbers, export of Arabic-only contacts, status write-set gate

Date: 2026-12-01. Re-integration after round 2 (BLOCKED 2026-11-06, held until import existed).

## State found after merging the integration branch

Contacts already use the kernel's custom fields (p09), attachments (p11), import and export (p14)
and audit (p07) through their registrations (`CustomFieldRecord`, `AttachmentRecord`,
`ImportRecord`, `ExportRecord`, `AuditedRecord`); no copies. Round 2's biggest gap is closed.
This round works the findings still open.

## Decisions

1. **A new contact's reference comes from document numbering (p10).** Document type
   `contacts.contact`, default `CT-` + 6 digits, never starts again, not gapless (a contact is not
   a tax document). A contact saved without a reference gets the next number of the working
   company's sequence; a typed reference is kept; a save never changes it. Why `CT-` and not `C`:
   the demo's 100,000 seeded references are `C000001...`, and a counter starting at 1 would meet
   every one of them. Sequences are per company but references are unique per workspace, so up to
   five numbers are tried when another company already holds one. Without the numbering module (a
   later module switch, p17), without a working company or without a sequence the contact is saved
   without a reference, as before; numbering never blocks a save. Imports do not take numbers: a
   5,000-row import would take 5,000 numbers one transaction each and the import-5000 comparison
   is timed (a file's own reference column still works). The module refers to numbering only through
   `Erp.Modules.Numbering.Contracts`. Write-set lines for `contacts.contacts.create` on
   `numbering.counters` and `numbering.issued_numbers` are added in `tests/Gates/permission-write-sets.txt`.
2. **English list export names an Arabic-only contact.** `ReportEngine.ListRow` falls back to a
   column's `ArabicField` when the English text column is empty (Name = nameEn, else nameAr). A
   re-import of our own export then finds a name in every row. Additive: only columns that declare
   an `ArabicField` and are empty are touched.
3. **CSV: an international phone number is written as it is.** `Exports.Quote` still prefixes
   `'` to any text starting with `= + - @ tab CR`, except a value made only of `+`, digits, spaces,
   hyphens and brackets that starts `+digit` (at least five digits): it holds no letter, function
   or reference a spreadsheet could run. `+1+cmd|...` and `=HYPERLINK(1)` are still defused
   (tests in `RenderingTests`).
4. **Gate backlog row 16.** New `tests/Erp.Gates.Tests/G2/ContactsWriteSetTests.cs`: as a user
   holding exactly `contacts.contacts.update` it edits an active and an archived contact (status
   never moves, no `is_active` in the audit trail, writes inside the reviewed set), is refused
   archive and restore (403, nothing written); as a user holding exactly `contacts.contacts.archive`
   it archives and restores (only `is_active` changes) and is refused an edit and a create. Plants P1
   (restore under update) and P2 (PUT sets is_active) both fail it.
5. Arabic duplicate warning joins its reasons with the Arabic comma (U+060C).

## Not done, with reasons

- **Archived contacts hidden by default.** The list's default view lives in the shared list kernel
  (p05: `initialState`); a per-list default view needs a kernel field and touches every list gate and
  the comparison tasks. Users can already pick the Active preset or save it as their default view.
  Routed to the list framework owner.
- **Foreign-currency credit limit offering the workspace's own rate.** Needs a rate lookup contract
  from p08 and a form field; the rate must be typed today. Open follow-up.
- **Import of the same file twice makes duplicates / update mode.** The import engine is p14's
  (`ImportEngine`); contacts already have `ContactsImportDuplicates` for matching. Routed to p14.
- **Arabic search 'محمد' budget (400 ms median).** Measured 438 ms at load 38 on this machine during
  other agents' runs (the stage is meant to run alone). The budget is not loosened. The cost is the
  exact count of a broad Arabic match in the shared list query (p05); no change made here.

## Processor time this round adds

One new gate class (one shared host, 5 requests per step) and small unit tests: well under 100 s of
processor time in the dotnet stage.
