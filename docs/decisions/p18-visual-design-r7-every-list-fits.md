# p18 round 7: every kernel list fits its values, and every navigable list is checked

Decision: the measured-fit rule of round 6 (a column asks for the room its widest value needs, once, and the grid
gives it) now covers flag columns (Document numbering "Counted": "Whole company"), and free text may ask for up
to 40 rem instead of 24 (the users list's Roles: "Staff, Company manager (ALN-DXB), Read-only (ALN-FZE)").
Reason: critic round 6 found 31 of 44 rows cut in Document numbering at 1366, 1440 and 1920 px and one Roles cell;
a flag's label is as short and as known as a date. A value longer than 40 rem (an audit line naming every changed
field) is the one thing a column does not make room for: it is cut at its own end and carries its title.

Room for the cut columns comes from the grid itself: minimum widths are measured values, and the remaining width is
shared by the columns' shares, so columns whose values are short give up room as the cut ones grow. In addition, the
side pane is 208 px (was 232) and a cell's side padding is 6 px (was 8), which is what lets the contacts list with
Emirate shown fit the Arabic 1366 px frame without sideways scrolling; the contacts Name column no longer asks for
the "wide" 14 rem minimum (its width is measured like any text column's).

Emirate on contacts: visible by default again (r5 critic's ask: at least as wide as "Ras Al Khaimah", which the
choice-label fit gives). No column was hidden to pass the check. City, Kind, Mobile and the other columns hidden
by default stay hidden for the reason r6 gave (they repeat what Organisation, Emirate and Phone say for most
contacts, and are one click away in the column chooser); Phone and Tags stay because the comparison task
export-filtered-list needs them in the export.

Check: tests/e2e/specs/design.spec.ts "every list in the navigation shows no cut text at <width>px in <language>"
(6 tests): opens every list the navigation names, at 1366, 1440 and 1920 px, in English and Arabic, and requires
that no cell of the first 25 rows is wider than its box (values over 40 rem excepted). The contacts check keeps the
no-sideways-scroll rule. Also fixed a race in the "look belongs to the user" test (the wait for the save began after
the click).

Not done: the audit log's Fields and Old-and-new-values columns (route: p07-audit) show long values cut with a title;
the sideways scroll of some settings lists at 1366 px is not asserted (users and branches in English still need it
in places, as r6 found); the check covers only cut text.

Tie rule: the design-checklist task is addressed by fixing, not by a tie. Processor time added: 6 cheap e2e tests
(about 3 minutes wall in one worker).
