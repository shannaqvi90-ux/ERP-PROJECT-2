# p10 numbering: the audit name of a sequence names its company (round 8)

Decision: `SequenceLabels.Apply` stores "<document type> . <company legal name>" (English and Arabic; Arabic falls
back to the English legal name) in `name_en`/`name_ar` of the sequence; counters take it from the sequence by their
database trigger. The company part is clipped, never the type, to the 200-character label.

Why stored, not built when read: the audit log reads a row's name from its own columns, also for old entries, and
shows the name "as it was called when it happened". The list and form still build the type name when read
(the company is its own column there), so renaming a company does not change old audit rows.

Seeder: sequences named by type alone (older rows) get the company added on the next seed run. Counters already
written keep their old label until their next change.

Also: audit values of a field named `*year` show as a plain year; the preview sentence joins each hyphen of a
number to the next character with a word joiner, so no line breaks inside a number; the number and prefix list
columns are wide. Processor time added: none measurable (one string join per save).

## Fix 1 (integration, round 8): the company attack's value sample

The integrator's alone verify failed one test, GateSelfTests.The_company_attack_catches_an_endpoint_that_widens_the_company_scope
(plant P1, paging oracle, never got company Y's po_box). Cause: the company attack sent `before.Strings.Take(25)` in table order and the
company-named sequence labels (numbering sorts before tenancy) used all 25. Fix, in the gate (outside this piece, minimal, broadens only):
`CompanySnapshot.Sample()` takes the first unique value of every column name, then fills to 25 in table order; used at the two places that
took 25 (G1CompanyIsolationTests.cs). Product unchanged: the label still names the company, stored. Run: Erp.Gates.Tests filtered to that
self-test, G1CompanyIsolationTests, G1TenantSourceTests and AuditGateTests, 18/18 passed in 7 m 39 s (Debug build, slot). Processor time of the
whole verify not measured here; the sample sends up to one value per column name beside the old 25, so expect a small rise on the company attack.
Note for p00: this edits p00's file; p00 may prefer its own form of the same change.
