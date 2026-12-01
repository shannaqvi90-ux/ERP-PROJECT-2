# p18: list columns sized to their values (round 6)

Decision: a choice column is at least as wide as its longest choice label in the current language
(0.56 rem per character plus padding, up to 16 rem), and its rendered values are also measured like dates
and amounts, so a column grows to the widest value on screen. Emirate therefore holds "Ras Al Khaimah"
and "Umm Al Quwain" in English and Arabic.

Reference columns with no reference source (the contacts Organisation column) use dir="auto" instead of
"ltr": an Arabic name is laid out right to left and is cut, if at all, at its end.

Kind, Mobile, City and Emirate are hidden by default on the contacts list (still in the column chooser and filterable). Phone (narrow) and Tags (narrow) stay visible: the comparison task export-filtered-list needs the Tags column menu and a Phone column in the export (r6 integrator pre-check). Emirate was hidden to make room; choice columns still size to their longest label when shown.

Reason: the round 5 critic found the first screen cut 66 cells and Arabic organisation names lost their first word.

Check: tests/e2e/specs/design.spec.ts "the first 25 contacts show no cut text ..." at 1366, 1440 and 1920 px in
English and Arabic. It names the column, text, needed and available width, and direction of each cut cell,
and requires the last column to be reachable without sideways scrolling.

Tie rule: not needed; the design checklist item is fixed in ours. Processor time added: one cheap e2e spec group (6 tests).
