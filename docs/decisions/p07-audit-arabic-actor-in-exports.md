# Arabic exports and prints name people in Arabic

Decision: the report engine's list-row builder (ReportEngine.ListRow) prints a Reference column's Arabic value
(the column's ArabicField, here actorNameAr) in an Arabic document, falling back to the label field (English name)
when no Arabic name exists. Before, the Arabic value was picked and then overwritten by the English LabelField.

Reason: the Arabic screen names people in Arabic; CSV, XLSX and PDF share this row builder, so one fix covers all three
(CLAUDE.md rule 5, printed documents). Test: AuditTrailTests.An_Arabic_export_names_the_person_who_made_a_change_by_their_Arabic_name_...
fails without the fix. Cost: no added processor time beyond one test (about 3 s).
