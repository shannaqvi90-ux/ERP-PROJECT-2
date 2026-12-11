# p16-contacts round 4: one reference sequence per workspace, and the create-contact tie

Date: 2026-12-05. Re-integration after round 3 (LOSS, 2026-12-05). Supersedes decision 1 of
`p16-contacts-round3-numbering-export-status-gate.md` (references from document numbering).

## 1. Contacts are numbered once for the whole workspace

**Superseded in round 5** by `p16-contacts-numbering-sequence.md`: references come from document
numbering's workspace sequence again. The counter below could give a number twice (a changed or cleared
reference was given again), so its statement that a number is never given twice was wrong.

**Fault found by the r3 critic.** Round 3 took a new contact's reference from document numbering
(p10), which keeps one sequence per company. A reference is unique across the workspace, because a
contact belongs to the workspace (`p16-contacts-workspace-directory.md`). Every company's sequence
started at `CT-000001`. The first company to number a contact kept its numbers; in every other
company `NumberAsync` met a taken number five times, gave up silently and saved the contact with no
reference. Each of those saves also left five issued numbers in `numbering.issued_numbers`, recorded
against a contact that held none of them.

**Decision.** A contact saved without a reference gets the workspace's next contact number, whichever
company the user works in: one more than the highest reference of the workspace written in the
automatic form (`CT-` and six digits, or more digits with no leading zero:
`^CT-([0-9]{6}|[1-9][0-9]{6,17})$`). Archived contacts count too. Contacts are never deleted, so a
number is never given twice.

- *Two saves at once.* `NumberAsync` takes `pg_advisory_xact_lock` on a key the database makes from
  `erp.current_tenant_id()` before it reads the highest number. Saves in one workspace take numbers
  one at a time until each transaction ends. Saves in other workspaces never wait on it, except for a
  hash collision, which costs only a wait and exposes no data. The statement is a constant, reviewed
  in `tests/Gates/tenant-bypass-sources.txt` (raw-ef-sql). It reads and writes no row.
- *Nothing outside the contact.* No counter table and no issued-number log. The number lives in the
  contact row, and the audit trail records it with the insert. A refused save (for example a
  custom-field value refused after the insert) rolls back and gives its number to the next contact.
  Gaps are therefore rare, and harmless: a contact is not a tax document.
- *Typed references.* A typed reference is kept, as before. One typed in the automatic form
  (`CT-000500`) moves the counter past it. Any other form (`C000123`, which is how the demo's
  100,000 seeded references are written, or `CT-0000099`) never moves the counter, and the counter
  never produces it.
- *No silent save.* When the highest automatic number has 18 digits (the reference column holds 30
  characters), the save is refused with `contactsCodeExhausted` on the reference field, in English
  and Arabic. Nothing is saved, and a typed reference still works.
- *Document numbering.* Contacts are no longer a numbered document type. The Document numbering
  screen showed one contacts sequence per company, and no company could change those sequences on
  its own without breaking uniqueness. `SequenceApiTests` counts 11 document types again, the count
  it had before round 3 added the twelfth. The audit labels for the type are kept, so the history of
  numbers issued under round 3 still reads. The module no longer references
  `Erp.Modules.Numbering.Contracts`.
- *Paths considered.* (a) A per-company prefix (`CT-AUH-000001`). Rejected: it labels a shared
  contact with one company's code, and it needs a new pattern token or seeding rule in p10's module.
  (b) Numbering every contact through the first company's sequence. Rejected: a user scoped to
  another company gets `numbering.companyNotAllowed`. (c) A counter table. Rejected: it adds a tenant
  table, its RLS, audit and gate entries, and it can drift from the rows; the highest existing number
  cannot.
- *Cost.* One advisory lock and one query over the workspace's references per contact created without a reference (a scan of its coded rows; about 100,000 in the largest demo workspace). No
  extra work for imports, which do not number, as before.

Tests:
- `ContactTests.Every_company_of_the_workspace_numbers_new_contacts_from_one_sequence_and_nothing_is_logged_outside_the_contact`
  (every company, consecutive numbers, no issued numbers or sequences for contacts).
- `Contacts_created_at_the_same_time_get_different_consecutive_references` (8 at once).
- `A_typed_reference_in_the_automatic_form_moves_the_counter_past_it_and_other_forms_do_not`.
- `When_no_automatic_reference_is_left_the_save_is_refused_on_the_reference_in_both_languages_and_nothing_is_saved`.
- The write-set gate `ContactsWriteSetTests` no longer exempts numbering writes for the creator, and
  it requires the created contact to hold its reference.

## 2. create-contact: tie accepted after trying to win (owner's tie rule, 2026-10-17)

Task `create-contact` (now committed in `gauntlet/compare/tasks/`). Odoo's best path:
67 keystrokes, 9 steps. Ours' pointer path: 67 keystrokes, 8 steps, faster on both machine and
human seconds. Ours' keyboard path (Alt+N, Enter): 70 keystrokes.

Paths tried:
1. Keyboard: Contacts, Alt+N, name, click e-mail, e-mail, click phone, digits, Enter. 70 keys
   (Alt+N counts 2, Enter counts 1).
2. Pointer: Contacts, New contact, name, click e-mail, e-mail, click phone, digits, Save. 67 keys,
   8 steps.
3. Typing only the 8 national digits, since the phone field shows +971 on focus and stores
   `+971 4 555 0142`. The instrument refuses this run as "entered off the clock". Its prefix rule
   (round 13, `declaredPrefixes`) credits a prefix only when the field shows it as the clock starts,
   and this task starts on the home screen. Starting the task elsewhere would bend the task, so it was
   not done.
4. Tab between fields: each Tab costs a keystroke, while a click costs none, so this path is longer.
5. Capitalising the name for the user, so it could be typed without Shift: rejected. It would change
   legal names such as "eBay FZ-LLC", and the stored value must be exactly what was asked.

Why ours cannot be shorter: every keystroke left is a character of the three values the task gives
(name 30 with Shift, e-mail 26, phone 11 = 67). Odoo's best path reaches the same floor. Ours already
needs one step fewer and takes less time.

## 3. Smaller changes in this round

- Section tabs of a record (kernel `SectionTabs`) read the section headings again after every render.
  Before, they kept the names from the first render, so after Alt+L with a record open they stayed in
  English on an Arabic screen. Tests: `screens.test.tsx` "on an Arabic screen every section tab ..."
  and "switching to Arabic (Alt+L) ...".
- Import field names now read as the list's and the form's names (Name (English), Name (Arabic),
  Organisation, TRN, and الهاتف المتحرك and الجهة in Arabic). Every list column name in both
  languages is an alias, so a list export imports back with every column matched. The old names stay
  as aliases. Test: `ImportTests.Every_column_name_of_the_contacts_list_in_either_language_finds_its_import_field`.
- A credit limit in another currency with no rate typed takes the currency module's rate for today in
  the workspace's time zone (latest within the module's age limit), as an import already did. It is
  refused only when no rate exists.
- Tried and withdrawn: showing Mobile instead of Phone by default (the dataset's contacts carry only a
  mobile number). Mobile numbers are wider, and the contacts list then needed sideways scrolling at
  1366 px in English and Arabic (design.spec.ts, p18's gate). Phone stays the default column, and
  Mobile is one column-chooser pick away. The export test now also asks for the mobile column by
  name.

Not done this round:
- Hiding archived contacts in the default view needs a default-view setting in the list kernel (p05).
- Offering the workspace's own currencies in the form needs a currency-list contract from p08.
- Showing Mobile by default (see above). A narrower column layout belongs to p18.
