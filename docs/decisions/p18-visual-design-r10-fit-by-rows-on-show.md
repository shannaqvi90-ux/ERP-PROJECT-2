# p18 r10: list columns fit the rows on show; several values are counted, never cut

Date: 2026-12-10. Piece: p18-visual-design, round 10 (serial-30).

## Problem

- Critic r9 (biggest gap): at 1366x900 in English the users list laid its columns out 16px wider
  than its frame (1160 in 1144), so it scrolled sideways and the frame cut a long Roles cell
  ("Staff, Company manager (ALN-DXB), Read-only (ALN-FZ") with no ellipsis. It fitted at 1366x768
  and in Arabic, so the fit depended on the rows on show. Odoo's users list fits at 1366.
- p17 r3's integration failed on design.spec.ts:321: /audit/log at 1366px scrolled sideways while
  its Fields column kept 520px and the rows the check reads needed 362px, when long audit rows
  written by other specs were present.

## What we found

Measured on a builder stack seeded as the verify stack (2,000 generated users) at 1366x900:

1. The users list's values really need more than the frame: name 157, e-mail 287, language 102,
   status 81, last sign-in 146 and roles 360px, with the 29px check box: 1,162 to 1,169px against
   1,144px. The one wide value is a list of roles. The list scrolled 13 to 25px sideways.
2. The column fit took the frame's inner width before the vertical scroll bar appeared (no resize
   fires for it), so the columns were fitted to 1,159px. The critic's guess was right.
3. A value's need was kept for every row drawn, the ten drawn below the frame included; a long row
   out of sight held room the list then scrolled sideways for (the audit log's Fields).
4. Cutting free text to avoid the scroll is not allowed by our own bar: design.spec.ts requires
   every value of 40rem or less in the first 25 rows to be whole (`a column must be as wide as its
   widest value`), and lets a list scroll only when its headers and values are wider than the frame.
   A first try that cut the longest free text with an ellipsis broke that check on the audit log and
   the users list, so it was dropped (rule 9: the check is not loosened).

## Decisions

1. **A cell of several values is counted, never cut (`kernel/lists/ValueList.tsx`).** The users
   list's Roles cell shows the roles that fit whole, in order, then "+N"; the cell's title and the
   count's spoken label name every role; the other roles stay in the cell for paper (print shows all,
   wrapped) and for copying. It tells the list two needs: every value whole (`data-need`, taken while
   the frame has room) and its first value with the count (`data-need-least`, kept when the frame is
   short). So the users list fits its frame in both languages at 1366x900, 1366x768 and 1280x900 with
   nothing cut. Widths are measured on a canvas in the cell's own font, in the render's task
   (kernel/overflowTitles `textWidth`, now exported); nothing is cached (the values are tenant data).
   Why not chips with a flex wrap: hidden chips need the same count to be visible, and a count needs
   measuring anyway.
2. **The frame's inner width is read again on every measure** (the scroll bar's room is taken from
   the columns), not only on a resize.
3. **Room is given in three steps** (`fitColumns(minimums, onShow, available, drawn)`): the values of
   the rows on show and the next three (one turn of the mouse wheel) are kept whole always; then the
   values of every row drawn (the ten drawn below the frame too) before any guess or the counted
   values of a list cell; then the guesses and every value of a list cell, while the frame has room.
   When even the rows on show do not fit, their needs are kept and the list scrolls, as the bar
   allows; a row drawn out of sight never holds room the list scrolls sideways for. (A first version
   with two steps cut e-mails of rows 20 to 24 at 1366x768 to give one user every role.) A value
   longer than 40rem is cut whatever the width, so it never asks to be kept whole. **New rows ask
   afresh**: a new search, filter or sort clears the values' needs (the headers' stay), so a column
   gives back room the rows it showed before needed.
7. **Robust to the data other specs add** (e2e runs on 2 workers from this run, so any spec may run
   before design.spec): after tenancy.spec and identity.spec had run, the Arabic branches list needed
   1.5px more than its frame and the top bar's search field was cut to 91 of 189px by the company
   chips of the added companies. The list frame's line is now drawn inside its edge (an outline, not
   a 2px border), and from 1280px the search field keeps its whole text while the company chips give
   way (they wrap out of sight; every company stays in the switcher). design.spec, print-paper,
   identity, tenancy, lists and currency specs were run on a stack that other specs had written to.
4. **The remaining browser drop-downs are the product's own** (SearchSelect): the list filter's
   Condition, the user form's company, role and "Starts work in", the branch line's Emirate. A web
   unit test (`kernel/forms/nativeSelects.test.ts`) now fails on any new `<select>` in a screen; the
   import mapping's two (p14-import-export, driven by the import-5000 task) are reviewed there and
   routed to p14. The hidden select inside SearchSelect now sits at the field's start: at its end
   the browser's 14px minimum stuck out of a narrow field.
5. **Ctrl K names users in the screen's language** (Arabic name on Arabic screens, as the users list),
   so every action on a user reads in Arabic too. Arabic labels no longer join a name with a tatweel
   ("اتصال هاتفي: {name}", "إضافة سعر صرف: {name}", and the passkey dialog titles).
6. **Focus stays where an action put it.** A dialog (the palette) gives the focus back on closing only
   when it was lost; a record opened from Ctrl K keeps its first field. "Add a rate for US Dollar"
   opens the new rate with the currency chosen and the focus in the rate.

## Gates made stricter

- design.spec.ts: the users list fits its frame (no sideways scroll, nothing cut, counted roles titled
  with every role) at 1366x900, 1366x768 and 1280x900, in English and Arabic, also after two pages
  down; Ctrl K's Arabic user names; focus in the rate after Add a rate; no browser drop-down in the
  list filter, the user form or the branch line (+9 e2e tests).
- Web unit tests: ValueList (4), the users fit at 1366 (columnFit), Arabic names in Ctrl K (2), no
  native select (2), and gate backlog row 23: every home figure that asks for attention names an
  act permission of its own module that is not a read permission (catches plant P2c).

## Processor time

Client-side only, no endpoint, table or job: +9 e2e tests (about 60 to 90 s of browser time) and
+9 web unit tests (under 2 s). No dependency added.

## Not done here

- The audit log (p07) still scrolls sideways at 1366/1440 when its Fields and Changes values are
  wide: those values are long free text of 40rem or less that our bar keeps whole. Its Fields value
  is a list of field names: rendering it with ValueList would let it fit; routed to p07-audit, who
  owns AuditLogPage.
- The import mapping's two native selects (p14-import-export).

## Integration fix (serial-30, after the integrator's alone verify of merge 4772fca8)

- The integrator's alone verify failed one e2e test: design.spec.ts:324 'every list in the navigation
  shows no cut text at 1440px in ar'. /audit/log cut the record ("Weekly clean-up ..." 230px in
  128px), the actor (115 in 106) and the changes (488 in 292) of rows drawn below the frame.
- Cause: p00 r27 (838ed233) made design.spec judge every row the list has drawn (32 at 900px), not
  only the first 25, because the list sized its columns for every drawn row. Step 3 of decision 3
  above let the drawn rows out of sight give way when the frame was short, so they were cut.
- Fix (`columnFit.ts fitColumns`): every drawn row's values are kept whole always. When they do not
  fit the frame, their needs are kept and the list scrolls sideways (the audit log at 1366/1440, as
  the bar allows); the guesses and the counted values of a list cell still come after them. The
  three needs stay (the rows on show are part of the drawn rows). The design check was not changed.
- The columnFit unit test that asserted the old step 3 (at 22rem and 20rem the drawn e-mail gave way
  to the rows on show) now asserts every drawn row whole at those widths, which is stricter.
- The users list still fits at 1366x900, 1366x768 and 1280x900: its design.spec tests already judge
  every drawn row with the same check, so its drawn rows fitted before this change.
- Processor time: no new test; unchanged.
- Fixer's targeted run (2026-12-11, own stack b-p18-visual-design seeded as the verify stack, 2,000
  users, 2 worker sets): web tsc passed; vitest 894 of 894; Erp.Gates.Tests filtered to
  G1TenantSourceTests, MoneyGateTests, G1ClientStateTests, G2ClientAddressCodeTests,
  LicenceGateTests and AuditGateTests 30 of 30; the whole Playwright suite with 2 workers 221 of 221
  (8.8 min wall); then, on the same stack after every other spec had written its data (long audit
  rows included), design.spec's every-list sweep (1366/1440/1920, en and ar) and the users-list fit
  tests again: 18 of 18. The full ./erp verify was not run (the integrator's alone run does that).

