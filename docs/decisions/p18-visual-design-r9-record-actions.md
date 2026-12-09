# p18 round 9: the command palette acts on the records it finds

Critic p18 round 8 (LOSS), biggest gap, open since round 3: direction G's palette is meant to "find
records and act on them, Tab for a record's actions" (owner decision #52, docs/design/samples/g/note.md
line 31), but Tab on any record offered only "Open …" and "Copy the name". Second open G item: the home
line read "103,666 things need you today" and "Do these first" led with 95,654 users who never signed in.

## Record actions are registered by each module (extensions `recordActions`)

- A palette source names the kind of record its results are (`PaletteSource.type`, the audited record
  type `schema.table`) and may hand the actions fields of the record (`PaletteItem.data`: e-mail, phone,
  TRN, whether it is active or was ever signed in to).
- A module registers `RecordAction`s for a kind: a permission (and `requires`), an optional `when`
  (record data, the signed-in user's id and permissions), and either
  - `command` (and `then`): the palette opens the record and runs that command of the record's own
    form, the same command its button runs (Reset password, Sign out everywhere, Delete user, Copy role,
    Delete role, Archive/Restore contact, Run again/Cancel a job, open the Sign-in history tab); or
  - `run`: done at once with the record found (write an e-mail via mailto:, call via tel:, copy the TRN
    or e-mail with a toast, add a rate for a currency, show a currency's rates).
- The panels every record form offers (history, files) become entries too when they name a
  `paletteLabelKey`; files apply only to kinds that take files (`appliesTo`).
- `collectExtensions` refuses an action with no permission, with both or neither of command and run, or
  for a kind no palette source finds.

Why not let each source fill `PaletteItem.actions` itself: the kernel then could not check permissions
the same way for every module, and a gate could not enumerate the actions. A declarative registry is
filtered in one place (`offeredRecordActions`) and is what the G2 tests and plants judge.

## A record's command runs only for that record

Commands gained an optional `record` (the id of the record they act on). A record action waits
(`PendingCommand`) for its command registered with that record's id, so a command of the record shown
before (still mounted for a render while the address already names the new one) can never run for the
chosen record. Tagged: user reset / sign-out / delete (both on Details and from other tabs), unblock and
approve device (once the history is loaded), role copy and delete, job rerun and cancel, contact archive
and restore, form tabs (`FormTabs record`), panel toggles, and the new `forms.panel.<key>.show` (shows a
panel, never hides it; kept out of the "On this screen" list with `palette: false`, found by the new
`useEveryCommand`). The form's own `enabled` check is the second check, as for its button: an action the
form then does not offer runs nothing and the status line says so.

## Home: things are kinds of work, listed by urgency

The home line counts the kinds of work waiting (figures marked `attention` above zero), as G's dashboard
does ("4 things need you today", each with its number), not the sum of their rows. Figures say how
urgent they are (`urgency`, lower first; failed jobs 10, users who never signed in 60) and "Do these
first" lists by urgency, then by size, up to five, with "most urgent first" beside its title. Every
attention figure must name its urgency (HomeDashboard.test).

## Selects

`SelectField` is always the product's own drop-down with search (SearchSelect), however few its choices,
so no record form shows the browser's select or its chevron (the Arabic rate form's quote currency sat
under the currency's ▾). The export format and the numbering preview's branch use it too. Not converted
this round, because each is another piece's screen with its own tests built on a native select: the list
filter's operator (kernel lists), the company form's quick branch line emirate (p02), company roles and
the default company (p03), and the import mapping (p14). SearchSelect gained `label` and `placeholder`.

## Text that did not fit (Arabic, 1366 px)

The contacts search placeholder ("ابحث بالاسم أو البريد أو الهاتف أو المرجع أو الرقم الضريبي", from 70 to
58 characters: the screen already says it is contacts) and the top bar's palette field ("ابحث عن شاشة أو
سجل أو أمر", 36 to 26). design.spec measures both at 1366 px. The rate form's currency choices show the
Arabic currency names on Arabic screens (route p08 from round 8, a one-line fix).

## Gates

- paletteActions.test.tsx, "record actions in the command palette": declared whole (permission, kind,
  English and Arabic names); every command a record action runs is registered with `record` (static);
  the permission filter for every action and each of its requires; Tab lists per record and per user in
  EN and AR; a reader is offered nothing that changes a record; the wrong-record guard; a reader sweep
  that runs every entry Tab offers on every record (no write, no new record, nothing offered that the
  form then refuses); the control with every permission finds the writes the buttons make.
- Ratchet: g2.paletteRecordActionsChecked 18, g2.paletteRecordEntriesSwept 14, suite.webUnitTests 859,
  rules.webStrings 1955.
- palette-plant-self-test.mjs: plants PR1 to PR6 (permission dropped, requires dropped, record guard
  dropped, an action declared under a read permission, a panel offered without its permission, a
  command registered without its record).
- extensions.test.ts: every module's home card is guarded by the permission of every screen its
  figures lead to (gate backlog row 22, generic now); declaration refusals for record actions.
- design.spec.ts: Tab on a demo contact in EN and AR opens it with its history; a viewer is offered
  nothing that changes it; no browser select on the Arabic rate form and the contact form, Arabic
  currency names; Arabic fit at 1366; the home line equals the kinds of work and "Do these first" lists
  each once.

## Processor time

No new endpoint, table or list column; the dotnet stage is unchanged. Web unit tests grow by about 25 s
of test time (13 tests, the reader sweep and control about 20 s), e2e by 6 tests (about 40 s), the
palette plant self-test by 6 plants (each a filtered vitest run, about 15 to 30 s). Expected under 300 s
of processor time in all.
