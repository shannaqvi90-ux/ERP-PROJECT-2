# p16-contacts round 5: contact references from document numbering's workspace sequence

Date: 2026-12-10. Re-integration after round 4 (LOSS, judged 2026-12-07). Supersedes section 1 of
`p16-contacts-workspace-references.md` (the in-module counter). Section 2 of that record (the
create-contact tie) still stands.

## The fault (round 4 critic's biggest gap)

Round 4 numbered a new contact with one more than the highest `CT-` reference any contact of the
workspace held. The counter was made from the references contacts hold right now, so a number could be
given twice: change or clear the reference of the highest-numbered contact, and the next new contact got
that same number (the audit trail showed one code inserted for two contacts). A typed
`CT-999999999999999999` stopped automatic references for the whole workspace. And the format was fixed:
a company could not use `CUS-`, a year or its own padding, because contacts were not a document type of
document numbering at all.

## Decision

Contacts take their references from document numbering (p10) through its public contract only
(`Erp.Modules.Numbering.Contracts`):

- **One sequence for the whole workspace.** `ContactsModule` registers the numbered document type
  `contacts.contact` with `Scope: NumberScope.Workspace` (`AddNumberedDocumentType`), which replaces
  p10's stand-in of the same key and keeps its defaults (`CT-`, six digits, never starts again, gapless).
  Every company shares one counter, so no two contacts of any company get the same number. The name of
  the type is numbering's string `numbering.documentType.contacts.contact`; it stays defined once, in
  numbering's resources (the string catalogue refuses a key defined twice, and this round does not edit
  the numbering module).
- **The workspace chooses the format** on the Document numbering screen ("Contact · All companies"):
  prefix and suffix with `{YYYY}`, `{YY}`, `{MM}`, padding, when it starts again, gapless or not. The
  screen's preview is the reference the next contact gets
  (`The_document_numbering_preview_is_the_next_contacts_reference_and_a_format_chosen_there_is_used`
  changes the format to `CUS-{YYYY}-` with five digits and creates a contact with it).
- **Taken in the save's transaction.** `NumberAsync` calls `IDocumentNumbers.TakeAsync` with
  `NumberRequest.ForWorkspace("contacts.contact", today, contactId)` only after every other check
  passed, right before the insert. With the default gapless sequence the number is taken inside the
  request's own transaction: a refused save (for example a custom-field value refused after the insert)
  rolls back and gives the number back, and two saves at once take theirs one after the other (the
  counter row is held until the first commits; numbering answers `numbering.busy` after 10 s). If the
  workspace switches gapless off, numbering takes the number in a short transaction of its own and a
  refused save leaves a gap, as for any other document type. The date is today in the workspace's time
  zone, the same day the numbering screen previews with.
- **Never given twice.** Numbering records every number with the contact it went to
  (`numbering.workspace_issued_numbers.source_id`) and never gives a number of a period twice, whatever
  happens to the contact's reference afterwards. A changed or cleared reference is therefore never
  given again (`A_reference_changed_or_cleared_after_it_was_given_is_never_given_to_another_contact`,
  the round 4 critic's repro).
- **Typed references** are still allowed and still checked for uniqueness in the workspace. They never
  move the sequence (`A_typed_reference_never_moves_the_sequence_and_a_number_a_contact_already_holds_is_passed_over`
  types the next number plus one and the sequence's highest possible number; automatic references go
  on as before). When the sequence reaches a number a contact already holds as a typed reference,
  `NumberAsync` looks at the next number first (`PreviewAsync`), takes it with the holder as its source
  (so the record says truly which contact holds it, never the contact being saved, the round 3 fault),
  and takes the next one. At most 2,000 numbers are passed over in one save; beyond that the save is
  refused on the reference with `contactsCodeSeriesTaken` (English and Arabic), and the workspace moves
  the sequence on under Document numbering or the user types a reference. A race between the preview
  and the take (another save taking the previewed number first, possible only before this transaction's
  first take of a gapless sequence) is handled by checking the number actually taken; only a race that
  also meets a typed reference can record one passed-over number against the contact being saved.
- **A format a reference cannot hold.** Numbering allows `#` and up to 30 characters of prefix and
  suffix; a contact reference is at most 30 letters, digits, dots, slashes, underscores or hyphens,
  starting with a letter or digit. When the next number does not fit, the save is refused on the
  reference with `contactsCodeSequenceUnfit`, naming the number, before any number is taken
  (`A_sequence_format_a_reference_cannot_hold_is_refused_on_the_reference_in_both_languages_and_nothing_is_saved`).
  The reference rules are not widened: they are what imports, exports and other modules already rely on.
- **Numbering's refusals** (`numbering.busy`, `numbering.sequenceMissing`, ...) are answered as 409 with
  numbering's own message in the caller's language (`problem.numbering.*`, English and Arabic).
- **Imports do not number**, as before: an imported row without a reference stays without one (the
  import-5000 comparison is unchanged). Typed references in an import are checked for uniqueness as
  before, and an automatic number later passes over any of them it reaches.

## Paths considered

1. Keep the in-module counter and add a counter table to contacts. Rejected: it duplicates what
   numbering already does (records, format, screen), and the format would still be fixed.
2. Refuse a typed reference that the sequence could give later. Rejected: the contract gives the next
   number, not the pattern, so "could give later" cannot be decided exactly without reading numbering's
   tables (not allowed across modules); it would also refuse references carried over from another
   system.
3. Take first and check the holder afterwards. Rejected: a passed-over number would be recorded
   against the contact being saved, the fault the round 3 critic found.

## Gates

- `ContactsWriteSetTests` (G2) now requires a creator's writes to be: the new contact, one record of
  its own reference in `numbering.workspace_issued_numbers` with the contact as source, and only
  `next_value`, `last_issued`, `last_issued_at` of the contact sequence's own counter; anything else
  in numbering is a finding. These rows are judged there, record by record, as
  `NumberingWriteSetTests` judges the sequences' own: the generic write-set gate sends a reference with
  every create, so it never takes a number, and a line in `tests/Gates/permission-write-sets.txt` that
  no generic request uses is refused by that gate.
- The reviewed raw-SQL entry for round 4's advisory lock is removed from
  `tests/Gates/tenant-bypass-sources.txt` (the lock is gone).
- `tests/e2e/specs/numbering.spec.ts` checked that the contact sequence row shows `CT-000001`. Contacts
  now use that sequence, so other specs of the same run (contacts, custom fields) move it on before
  this spec runs; it now checks the default pattern (`CT-` and six digits). The exact next number is
  checked against the next real reference by the contacts API test above.

## Cost

Per contact created without a reference: a preview (two small reads), a holder lookup on the indexed
reference, and the take (an upsert and an insert), instead of round 4's advisory lock and regex scan
over every coded contact (about 85 ms at 115,000 contacts). No change to imports, lists or seeding.
Processor time this round adds to `./erp verify`: five API tests in `ContactTests` (about a second)
and a few more statements in `ContactsWriteSetTests`.
