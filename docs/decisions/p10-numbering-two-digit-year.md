# p10 round 10: which typed digits count as a year (owner rule 8, two-digit form)

Date: 2026-12-07. Status: accepted. Rule: docs/compliance/vat-tax-document-numbering.md, rule 8, signed off by the
owner on 2026-12-05 (needs-human #74, "MANZOOR", for the four- and the two-digit form). No other tax rule changed.

## The rule as built

A tax invoice or tax credit note sequence that never resets may not hold a year typed as text in its prefix or
suffix. `NumberPattern.LiteralYear(prefix, suffix, today)` (contracts) and `literalYear` (web, `pattern.ts`) find it;
`PUT /api/numbering/sequences/{id}` refuses with `validation.numberingTaxLiteralYear` on the field that holds it,
with the digits found as `{0}` in the English and Arabic reason ("… a year typed as text (26) …"). The screen
refuses the same before sending. "Today" is the workspace's calendar day (Asia/Dubai by default).

A **run** is a whole run of digits inside the typed text of the prefix or the suffix. Tokens (`{YYYY}`, `{YY}`,
`{MM}`, `{BRANCH}`) are not typed text and split runs. A run counts as a year when it is:

1. **four digits from 1900 to 2199** (`INV-2026-`, `INV2026`): as in round 9, unchanged;
2. **two digits that are the last two of today's year, the year before or the year after** (in 2026: `25`, `26`,
   `27`; `INV26-`, `TI/26/`, `INV-` + `/26`);
3. **four digits that are such a two-digit year followed by a month 01 to 12** (`INV-2612-`: December 2026 typed
   as text; a month typed with the year misleads the same way).

Every other run is kept: a branch, outlet or series number (`BR01-`, `S2-`, `DXB12-`), three or more digits
(`INV-123-`, `INV-260-`), four digits that are no year and no year-month (`INV-0026-`, `INV-2613-`), and two digits
outside the window (`INV-24-` in 2026).

## Why this window

- Two digits alone cannot say whether they are a year or a branch number. The window is the set of years an
  administrator setting up or changing a tax sequence actually types: the year being set up, the year just closed
  (a sequence prepared in January) and the next year (prepared in December). Those are the cases the rule exists
  for (a 2027 invoice printed `INV26-…`).
- Outside it, two digits are far more likely a branch, outlet or series number. Refusing every two-digit run
  (`00`–`99`) would refuse `DXB01-` and `S12-`, which are lawful and common; the owner's sign-off covers years only
  ("blocks nothing lawful").
- The four-digit form keeps its full range (1900–2199): four digits from 19xx to 21xx in a prefix are a year in
  practice.
- Known limit, recorded rather than hidden: a tax sequence typed with a stale year more than one year old
  (`INV23-` in 2026) passes the two-digit check. A branch numbered 25, 26 or 27 typed bare (`BR26-`) on a tax
  sequence that never resets is refused; the reason tells the user to use `{YY}`/`{YYYY}` with a yearly reset, or
  they can write the branch number another way (`BR-026-`). A yearly or monthly reset is not affected (rule 4
  already holds those to a year token).

## Tests

- Shared examples `tests/Erp.Modules.Numbering.Tests/pattern-examples.json`, `literalYears` (27 cases, refused and
  kept, including the window's edges at the century change): `PatternTests` (server) and `pattern.test.ts` (web)
  are held to the same answers.
- `SequenceApiTests.A_tax_sequence_that_never_starts_again_refuses_a_two_digit_year_typed_as_text_and_keeps_lawful_numbers`:
  through the API, EN and AR, the field and the digits in the reason; `BR01-`, `S2-`, a far two-digit run and
  `{YY}` with a yearly reset are saved.
- Web: `screens.test.tsx` refuses `INV26-` with "never" before sending and keeps `BR01-`.

Processor time added: a few small unit cases and one API test (well under 10 s).
