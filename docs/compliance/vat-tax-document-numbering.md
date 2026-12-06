# Numbering of tax invoices and tax credit notes

Checked: 2026-10-30. Signed off: the owner, 2026-10-30 (needs-human #32); rule 8 signed off 2026-12-05 (needs-human #74). Owning piece:
p10-numbering (sequence settings); later invoicing pieces keep rules 2 and 6.

## What the law requires

- A Tax Invoice carries "a sequential Tax Invoice number or a unique number which enables
  identification of the Tax Invoice and the order of the Tax Invoice in any sequence of invoices"
  (Executive Regulation, Article 59, Clause 1(d)). Clause 16, added for electronic invoices, does not
  lift Clause 1, so this also holds for an Electronic Invoice.
- A Tax Credit Note has no number requirement in Article 60 (Clause 1 lists items a to g; none is a
  number). An Electronic Credit Note needs "a unique identification" (mandatory fields document).
- No official publication found says anything about gaps in a sequence, restarting a sequence, or
  reusing a number (searched: the Executive Regulation, Ministerial Decisions 243 of 2025 and 197 of
  2026, the Electronic Invoicing Guidelines V 2.0, the mandatory fields document V 1.1, and the FTA's
  VAT Administrative Exceptions Guide).

## Rule (the product's, stricter than the law)

Applies to the document types `sales.invoice` (Tax Invoice) and `sales.creditNote` (Tax Credit
Note), and to every tax document type added later.

1. **Gapless, always.** The sequence is gapless and the setting cannot be turned off, through the
   screen or the API. A gapless sequential number satisfies both readings of Article 59(1)(d) and
   leaves nothing to explain to an auditor.
2. **A number is given once.** A number once given is never given again, changed or deleted. A
   cancelled document keeps its number (it is cancelled by a credit note or marked cancelled, never
   renumbered).
3. **Never backwards.** The next number may be set only before the first number of a period has
   been given; after that it follows on and cannot be moved.
4. **Reset only with the period in the number.** A yearly reset is allowed only when the pattern
   holds the year, a monthly reset only when it holds the year and the month, so every number stays
   unique within the company and its place in the order is clear. Without those tokens the
   sequence never resets.
5. **Pattern changes apply forward.** A change to the prefix, suffix or padding applies to the next
   number only. Numbers already given stay as they were. A change that could give a number already
   given is refused.
6. **One sequence per company and document type.** Each company (each registrant, with its own TRN)
   numbers its own tax invoices and its own tax credit notes, in separate sequences.
8. **No fixed year in a sequence that never resets.** When a tax document sequence never resets,
   its pattern may not hold a year typed as text, in four digits (`INV-2026-`) or two (`INV26-`).
   Otherwise every later year's invoices would carry the wrong year, which misleads customers,
   auditors and the FTA about where an invoice stands in the order (Article 59(1)(d)). The year comes
   only from the `{YYYY}` or `{YY}` token, and rule 4 decides when the sequence resets. The setting is
   refused with an English and Arabic reason (validation.numberingTaxLiteralYear).
7. **Changes are on the record.** Every change to a tax document sequence's settings is kept in the
   audit trail: who changed what, and when (CLAUDE.md rule 4).

Credit notes follow the same rule although Article 60 asks for no number: one rule for both is
simpler for users, and the stricter form already meets the e-invoice "unique identification".

## Sources

Federal Tax Authority, *Executive Regulation of Federal Decree-Law No. 8 of 2017 on Value Added
Tax*, Cabinet Decision No. 52 of 2017 and its amendments up to Cabinet Decision No. 100 of 2025
(issued 12 August 2025, effective 29 September 2025), consolidated, unofficial translation:
<https://tax.gov.ae//Datafolder/Files/Legislation/Executive-Regulation-of-Federal-Decree-Law-No-08-of-2017-Publish-18-09-2025.pdf>

> Article 59, Clause 1: d. A sequential Tax Invoice number or a unique number which enables
> identification of the Tax Invoice and the order of the Tax Invoice in any sequence of invoices.

> Article 59, Clause 16: Where a Registrant is required to issue a Tax Invoice in the form of an
> Electronic Invoice pursuant to Clause 5 of Article 65 of the Decree-Law or where the Registrant
> issues a Tax Invoice in the form of an Electronic Invoice on a voluntary basis, Clauses 2, 3, 5, 7,
> 8, 15 of this Article and any other Clause as determined in a decision issued by the Minister
> shall not apply.

> Article 60, Clause 1: g. Information sufficient to identify the supply to which the Tax Credit Note
> relates.

UAE Ministry of Finance, *UAE Electronic Invoice Mandatory Fields*, Version V 1.1, 28 October 2026:
<https://mof.gov.ae/wp-content/uploads/2026/10/UAE-Electronic-Invoice-Mandatory-Field-Requirements.pdf>

> 1 Invoice number | A unique identification of the Invoice.

(The same wording is given for credit notes.)

UAE Ministry of Finance, *UAE Electronic Invoicing Guidelines*, Version V 2.0, 26 October 2026:
<https://mof.gov.ae/wp-content/uploads/2026/10/UAE-Electronic-Invoicing-Guidelines_En.pdf>

> UUID: A Universally Unique Identifier that is a unique 128-bit number generated by an algorithm
> in the Electronic Invoicing System for distinguishing each Tax Invoice. This is generated in
> addition to the Electronic Invoice sequential number.

Not verified: Cabinet Decision No. 149 of 2026 (issued 1 September 2026, effective 1 October 2026).
Its file on mof.gov.ae now returns "Page not found", and the FTA's consolidated text above predates
it. The Ministry's announcement
(<https://mof.gov.ae/en/news/ministry-of-finance-announces-amendments-to-the-vat-executive-regulation/>)
lists medical products, employee accommodation, the capital assets scheme, input tax
apportionment, composite supplies and cash payments, and does not mention invoices or numbering.
Re-check Articles 59 and 60 when its text or a newer consolidation is published.

## Product today (2026-10-30)

p10-numbering r1 (87bb78f5) ships `sales.invoice` (`INV-{YYYY}-`) and `sales.creditNote`
(`CN-{YYYY}-`) as gapless by default, but an administrator can turn gapless off and change the
reset period freely. The p10 r1 critic also found a sequence that switches from yearly to never and
back within a year left stuck (every take refused), which rule 3 and rule 5 do not allow either.
p10 enforces rules 1, 3, 4, 5 and 6 for these types in its next round, with English and Arabic
reasons on screen; rules 2 and 7 hold already (the issued numbers' unique index and the audit
trigger) and later invoicing pieces keep rule 2.

## Owner's sign-off, 2026-10-30

The owner, asked to choose which settings are allowed for tax documents, answered: "yeh apnay
hisab se dekh lo, jo behtar ho wo karo" ("look at this your own way; do what is best"). The rule
above is the lead's recommendation that this answer approves. It is stricter than the law
requires, on purpose.

## Owner's sign-off of rule 8, 2026-12-05

p10-numbering r9 added rule 8 for four-digit years, and its critic asked to widen it to two-digit
years. The lead explained the rule to the owner with an example: a pattern `INV-2026-{00000}` that
never resets gives `INV-2026-00351` to a 2027 invoice. The lead recommended the rule because it blocks
a misleading tax invoice number and blocks nothing lawful. The owner answered "MANZOOR" (approved),
for both the four-digit and the two-digit forms. Other document types (purchase orders, delivery
notes and so on) are not affected. Source: the Executive Regulation, Article 59, Clause 1(d), linked
under Sources; checked again 2026-12-05.

