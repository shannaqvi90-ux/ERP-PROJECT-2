# p10 round 9: numbering in the full tenant export, and the r8 findings

Date: 2026-12-01. Status: accepted.

- **Export.** `numbering.counters` and `numbering.issued_numbers` are registered with `ModuleBuilder.ExportRecord` (p14's contract,
  `ExportEntities.For`), beside `numbering.sequences`. Reason: the register of numbers given is the proof that tax documents were
  numbered without gaps, and the counters let a tenant restart its numbering elsewhere. Labels in English and Arabic in the module
  resources. `TenantExportTests` now requires all three files.
- **Year in the audit change text** (`AuditTexts.Value`): a field named `*_year` prints as 2026, not 2,026.
- **Preview copy.** The preview keeps its word joiners (no line break inside a number), but copying from it strips them
  (`onCopy`), so a copied number pastes into search as typed.
- **Last numbers given** are ordered by time, then counter value, then id, so numbers given at the same instant read in order.
- **Tax sequence with a fixed year and no restart** is refused (`numberingTaxLiteralYear`, EN/AR on server and web).
- **Not done** (stay open): ISO period in history text, company code in the audit Record column, seeded counter `lastIssuedAt`
  versus register time. Route p00: the company-attack sample change only broadens the attack (not checked here).
- Processor time added: none beyond two small tests.
