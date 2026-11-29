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
