# p18-visual-design r8: right-to-left date field, lists that fit before they scroll, English left on Arabic screens

Round 7's critic lost the design checklist to Odoo on two counts, both fixable in ours.

## 1. The calendar button covered the day's first digit in Arabic

`web/src/kernel/forms/dateInput.tsx` keeps the text box `dir="ltr"`: a date is typed and read day/month/year, and a
half-typed `24/` must not have its slash flipped to the other side by the bidirectional algorithm. The box's
`padding-inline-end` (room for the button) therefore always meant the physical right, while the calendar button is
placed at `inset-inline-end` of the right-to-left wrapper, which is the left. In Arabic the button sat exactly where
the text began.

Choice: keep the box left to right and the button where an Arabic reader expects the end of a field (the left), and
move the room and the text under the wrapper's direction: `[dir="rtl"] .date-input > input` takes the button's room
as `padding-inline-start` (the box's own left) and sets the date at `text-align: end` (the right, where an Arabic
reader starts). Only logical properties are used, so ShellGateTests' physical-direction rule still holds. A field with
no picker (`noPicker`, the box alone) keeps an ordinary padding on both sides. `:dir(rtl)` was not used: the project's
CSS uses `[dir="rtl"]` everywhere and a CSS transformer may rewrite `:dir()`.

Rejected: giving the wrapper `dir="ltr"` (the calendar popup inside it would then lay out its Arabic month and
weekdays left to right); physical `left`/`right` (refused by the gate, and would not mirror).

Check: design.spec "no icon is drawn over the text of a field on any screen, record, new record or date filter, in
ar / en". For every field of every navigation screen, the first record each list opens (each of its tabs), a date
column's filter (with a date typed in) and a new exchange rate (Alt+N, its date filled), it samples the field's
text area (its box less border and padding) every 3 px and fails if the topmost element there is anything inside the
field's own wrapper but the field. It requires that date fields were seen.

## 2. Settings lists scrolled sideways at 1366 px while near-empty columns kept their type's width

A column's minimum is the larger of its type's guess (10 rem for text, 6.5 rem for a number), its header estimate
and what its values were measured to need. Six columns of guesses can exceed a 1366 px frame although the values are
short, and the list then scrolled while Digits (one digit) kept 132 px.

Choice (`web/src/kernel/lists/columnFit.ts` `fitColumns`, used by ListView with no record open): when the minimums
together are wider than the frame, every column gives up the same fraction of the part of its minimum that its
header and measured values do not need, just enough to fit. A header's floor here is estimated low (0.45 rem a
character plus 2 rem for the column menu and padding); a header or value cut at that width is measured by the
existing effect and asks for exactly the room it lacks, so nothing stays cut (the r6/r7 "no cut text" checks still
pass). When even the needs do not fit, the needs are kept and the list scrolls. With a record open, the existing
"columns waiting behind a marker" rule (shownColumns) is unchanged.

Result on the e2e stack (2,000 generated users): companies, branches, Document numbering, currencies and rates fit at
1366, 1440 and 1920 px in both languages. Two lists still scroll, each with every column at its need:

- Users at 1366 px: the e-mail (295 px of text in Arabic) and the Roles list (356 px) with five headers come to about
  1,180 px in a 1,144 px frame. Fitting would mean cutting a value, which the "no cut text in the first 25 rows"
  check forbids (and rule 9 forbids loosening it). It now scrolls by about 30 px, with no spare room in any column.
- The audit log (p07): its Changes values run to 1,300 px. Its Record type column used to keep 208 px for 106 px of
  need; the fit takes that back.

Check: design.spec "every list in the navigation shows no cut text at <width>px" now also fails when a list scrolls
sideways while any column is wider than its header and every value of its first 25 rows by more than 16 px, and
fails outright when companies, branches, Document numbering, currencies or rates scroll at all.

## 3. Words left in English on Arabic screens

The lead's promo recording found the contact panel's tabs in English. design.spec "in Arabic no label, tab, heading,
placeholder or button on any screen or open record is left in English" opens every navigation screen and the first
record of each list (every tab), and reads every visible text node and every placeholder, aria-label and title for a
Latin word of three letters or more with no Arabic letter. Data is not product text and is left out: list cells,
field values, `<bdi>` (names isolated as typed, such as file names), `<code>`/`<kbd>`, key chords (Alt+N), codes in
capitals (AED), e-mail and web addresses, and anything marked `translate="no"` (a name or code) or `lang` other than
Arabic (the language switch naming English, a tenant's English name).

To let the check tell data from labels, data spots were marked: a saved record's title in RecordForm (`translate="no"`;
a new record's title is still checked), shared and personal view names in the view tabs (built-in views are still
checked), the tenant's code and time zone on the tenant page, and a job's technical type key in the job panel (shown
beside its translated name). The seeded shared view "Team view" is a name a person gave a view, so it is data and is
no longer counted; the critic's earlier note about it is answered here rather than by renaming demo data.

The check passed on the stack, including the contact panel's tabs as merged from p16.

## Gate backlog

Rows 22 and 23 (owner p18) are already covered on the integration branch: kernel/extensions.test.ts "guards every
home card with a permission" asserts the identity card's `identity.users.read`, and HomeDashboard.test.tsx "has an
act permission on every attention figure of every module" fails when any attention figure lacks `actPermission`.

## Cost

Three new e2e tests (about 2.5 minutes wall in one worker) and extra measurement inside six existing ones (a few
seconds). No .NET change. The column fit adds one array pass per render of a list.
