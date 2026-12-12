# p13 approvals: bodies the shared gates can build, and the writes they cannot

Date: 2026-12-05. Piece: p13-approvals (round 2). Status: accepted for the parts p13 owns; the rest is routed to p00.

## What round 2 found

Round 1 could not be integrated because the G1 HTTP attack took the notification kind key `identity.invitation` (a
code the server registers in C#) for a tenant-B marker. With p00's fix emulated locally (the seven registered kind keys
added to `ProductStrings`, never committed), shares 1 and 2 of the attack (2 h each, load 13 to 90 from other agents'
targeted runs) found **no leak** on any endpoint, but failed on p13's own writes: both tenants' own writes were refused.

- `POST /api/approvals/rules`, every variant, 400 `steps[0].approvers`: a step named approvers as `{kind, id}`; a
  generated `id` field is filled with the tenant id (there is no table to take an `id` from), so no approver was real.
- `PUT /api/approvals/rules/{id}` with `conditionKind=amountAtLeast|amountAbove`, 400 `thresholdValue`: the edit and save
  sends the rule as read; a rule for every record was stored without an amount, so switching its condition back had none.
  With `approvers.kind=user` the read role id was sent as a person.
- `PUT /api/notifications/preferences`, 400 `preferences`: the document described the body with the shell's
  `language` and `numerals`. Notifications' body type and Identity's were both named `UpdatePreferencesRequest`; the
  OpenAPI generator names a schema after the short type name, so one description served both operations.
  `RecordTypeDto` (Approvals and CustomFields) had the same fault; `UserAccessDto` (Tenancy and Identity, not p13's)
  still has it as a response type.
- `POST /api/approvals/requests` 404, `.../approve` 404, `.../recall` 404, `.../reject` 400 `comment`.

## Decision (p13's own code)

1. **A step names its approvers as `roleIds` and `userIds`** (two lists of ids, together 1 to the step's limit), and the
   read step carries the same two lists beside the `approvers` it shows by name. A client sends the step back as read, a
   generated body names a real role and a real person, and a role can no longer be sent as a person. The form sends the
   two lists.
2. **A rule for every record keeps the amount it was given, apart and unused**: `approvals.rules.kept_threshold_value`
   (numeric(19,4), with `threshold_currency`), filled only while the condition is `always`; `threshold_value` stays null
   for such a rule, so the engine, the list, its filters, sort, print and export are unchanged (no amount for an
   `always` rule). The form shows the kept amount, so switching back to an amount condition finds it; the edit-and-save
   round trip does the same. The check constraint `ck_rules_threshold` names both columns. A kept amount is checked like
   a used one (not negative, not over the limit).
3. **A rejection takes a required body** (`RejectionRequest`, with a documented comment); before, the optional body was
   documented as optional while the handler refused every rejection without a comment.
4. **A rule's priority out of range (1 to 9999) is refused with a reason** (`approvalsPriorityRange`, both languages);
   before, a priority of 0 reached the database check constraint and answered 500 (found by `G1ApprovalsAttackTests`).
5. **A step needs no name**: an unnamed step is called "Step n" in the language of the person saving (as if typed;
   the name is the rule's own text from then on). The G2 write-set gate now recognises `roleIds`/`userIds` as references
   and gives roles and users a dependent by creating a rule whose step carries only the reference; a step without a
   name was refused, so the deletes and changes of roles and users were never judged with a rule naming them.
6. **p13's body types have names of their own**: `UpdateNotificationPreferencesRequest`, `NotificationPreferenceChange`,
   `NotificationPreferenceDto`, `ApprovableRecordTypeDto`. JSON is unchanged.

## Gates (stricter)

- `tests/Gates/permission-write-sets.txt`: `approvals.rules.update` writes `kept_threshold_value`, and deletes the rule's
  old `rule_steps` and `rule_approvers` when its steps are replaced (the generic G2 write-set gate reaches them now that it
  can build a valid rule). `tests/Gates/write-set-unexercised.txt`: `PUT /api/notifications/preferences` removed (the
  gate now reaches it: its body was documented as Identity's).

- `Rules/OpenApiRequestBodyGateTests`: every operation that binds a JSON body documents exactly that body type's fields
  (ratchet `rules.openApiRequestBodiesMatched`). It fails on any two same-named body types again. It checks request
  bodies only, so `UserAccessDto` (a response) is left to its owners (p02/p03) and named here.
- `G1/G1ApprovalsAttackTests`: the whole G1 HTTP attack (`IsolationAttack`, every phase and judgement) on
  `/api/approvals/` and `/api/notifications/` only, as p11 and p14 have for their surfaces (ratchet
  `g1.approvalsEndpointsAttacked`). It reports p13's own write failures in minutes instead of after the hours-long shares.
- `ApprovalsFlowTests`: the rule read is saved back as read (roles and people), the kept amount, the list showing none
  for an `always` rule, refused steps (unknown person, no approver), the rejection without body or comment.

## What p13 cannot fix: writes the gate's single actor cannot make succeed (routed to p00)

The attack's own writes are all made by one actor, the tenant's administrator, on records found by name: a body id
comes from the table named like the field (`roleIds` → `roles`), else the tenant id; a route id comes from the records the
same collection's POST created, else the first ids of tables named like the route. Approvals need things that model has
no way to give:

- **`POST /api/approvals/requests` names a record by kind and id** (`recordType`, `recordId`: the contract that makes any
  module's record approvable). No table is called `records`, so `recordId` is the tenant id and the answer is 404.
- **`approve` and `reject` are decided by an approver who is not the sender** (nobody approves their own request: a
  control a business needs, not to be weakened for a test). The request the route uses is the one the administrator just
  sent, so the administrator is never its approver (403). And both actions take the same route id: after one decides a
  request the other cannot (409), whatever the order.
- `recall` works on the administrator's own request once the submission succeeds.

What the gate would need (p00's machinery; p13 does not edit it): a way for a module to tell the attack how to build
such a write, for example (a) a body field documented as a reference to a kind of record (`recordType` names the
kind, so the attack can take an id of that kind's table, here `approvals.demo_requests`), and (b) writes made by a
second actor of the same tenant (an approver who is not the sender) on a record the first actor prepared, each action
on a record of its own. Until then, the G1 HTTP attack and `G1ApprovalsAttackTests` fail on these four writes for both
tenants; they are not skipped, allowed or loosened (CLAUDE.md rule 9).

## A gate false positive found on the way (routed to p00)

`G1ApprovalsAttackTests` reports 20 "answers that tell tenant B's records apart from none" on every list of the surface:
`GET /api/approvals/rules?sort=P13048` answers 400 `list.sortSyntax`, while the control `sort=s83559` answers 400
`list.unknownColumn`. The marker starts with a capital letter and its control with a small one, and the kernel's sort
parser treats a key that does not start with a small letter as bad syntax; no tenant data is involved. The control
generator (p00's `ControlFor`) should keep each character's kind (capital, small, digit).

## Processor time

Rules and request handlers: no measurable change. Added gates: `OpenApiRequestBodyGateTests` reads the document
the other OpenAPI gates already load (under a second); `G1ApprovalsAttackTests` runs the attack on 33 endpoints:
5 min 43 s wall inside a 15-minute targeted gate run (192 tests, 1,578 s user + 346 s system processor time in all) at
load 2 to 7; its own share is estimated at about 600 s of processor time per verify (not measured alone).

## Round 2, fixer 1 (serial-28): confirmed blocked on p00

- Head 81badde1 already holds the integration branch (971631d4); p00 r25 is not integrated yet.
  p00 r25's branch (98745f14) carries the catalogue-key marker fix (C) but neither a
  record-reference body field / second same-tenant actor (A) nor a ControlFor that keeps each
  character's kind (B). Both live in p00's G1 machinery (TenantActivity.cs, ControlCorpus.cs),
  which p13 may not edit.
- Re-ran `dotnet test tests/Erp.Gates.Tests -c Release --filter FullyQualifiedName~G1ApprovalsAttackTests`
  through verify-slot.sh at load 0.4: failed in 4 m 46 s (processor 596 s). Same findings: the four
  approval request writes answer 404 for the administrator (13 times each), and the sort false
  positive on the five p13/notification lists with tenant B markers P25256, P97012, P67348. These
  markers are Contacts' seeded PO boxes ("P" + five digits, ContactsSeeder.cs:262), not p13 data;
  their controls start with a small letter, so the kernel's list sort answers list.unknownColumn
  for the control and list.sortSyntax for the marker.
- No product change in p13 can make an administrator approve their own request or a gate
  control keep a capital letter, so this fixer changed no code.

## Round 2, fixer 2 (serial-28): still blocked on p00, no code change

- Integration branch unchanged since fixer 1 (971631d4, already merged); p00 r25 (98745f14) still not
  integrated and still without (A) or (B). Product and test code unchanged since fixer 1's run, so the
  approvals attack was not re-run (it would repeat fixer 1's 596 s run on identical code).
- Why (B) shows only in the scoped run: the builder's four full G1 HTTP shares sent no `sort=P…`
  value at all. A column's eight smallest tenant B values (VictimValues, `ORDER BY v LIMIT 8`) are
  the markers; in the full run tenant B's own generic writes add digit-only values that sort before
  "P…", so the capital-first PO boxes are not drawn. In the approvals-only run nothing displaces them.
  The false positive is therefore data-dependent and lives wholly in p00's control draw
  (ControlCorpus.Shape lower-cases every letter); widening p13's attack scope to hide it would be
  masking, so it was not done.
- (A) cannot be met in p13 either: `recordId` is the generic record-reference contract (renaming it to
  match a table would break the approvable-record contract), and the rule that nobody approves their
  own request stays.

## Round 2, fixer 3 (serial-28): still blocked on p00, no code change

- Checked on 2026-12-05: the integration branch is still 971631d4 (already merged into the piece), and
  p00's branch head is still 98745f14 (r25, not integrated, without (A) or (B)). Product, test and
  gate code are the same as in fixer 1's 596 s attack run, so it was not re-run. The lead's constraint
  keeps p00's G1 machinery (TenantActivity, ControlCorpus/ControlFor, NonInterference) out of this piece's hands.

### Round 2, fixer 4 (2026-12-05)

Nothing has changed since fixer 3: the integration branch is still 971631d4 (already merged
into the piece) and piece/p00-foundation is still 98745f14 (r25), which holds neither (A) a body
field documented as a reference to a kind of record plus own writes by a second user of the same
tenant, nor (B) a ControlFor/Shape that keeps each character's kind. Product, test and gate code
are unchanged, so the attack was not re-run (fixer 1's run: 4 min 46 s, 596 s processor time,
load 0.4, same failures). No product, test or gate change made.

### Round 2, fixer 5 (2026-12-05)

Same state as fixer 4: integration branch 971631d4 (merged), piece/p00-foundation 98745f14 without
(A) or (B). No product, test or gate change; the attack was not re-run on identical code. Round 2's
five fixes are spent; p13 waits for p00 to integrate (A) and (B).

### Round 2, integration fixer 1, serial-28 (2026-12-06)

Merged the integration branch at 5dd9e868 (p00 r25 merge 29b63451, p11 r5 merge b1c441ee) into the
piece as 8022c72a; the only conflict was gauntlet/ratchet.json's suite minimums, resolved to the
higher of both sides (dotnet 1283, web 850, e2e 195). Neither (A) nor (B) is on the integration
branch: ControlCorpus.Shape still turns every letter into a random small letter, and
TenantActivity.OwnIdFor still falls back to the tenant id for `recordId` (no `records` table) with
no second same-tenant user for approve/reject. These files are p00's G1 machinery and were not edited.

Re-ran `dotnet test tests/Erp.Gates.Tests -c Release --no-build --filter FullyQualifiedName~G1ApprovalsAttackTests`
through verify-slot.sh (slot taken 2026-12-05T21:10:07Z, load 0.3 at start, about 4.4 at the end):
failed in 5 m 8 s, 643 s processor time (user 491 s, system 152 s), 1.1 GB peak. Same two findings
as fixer 1, nothing new: 20 sort-marker oracles (`?sort=P<digits>` answered list.sortSyntax, its
small-letter control list.unknownColumn) on GET /api/approvals/{rules,requests,demo,delegations}
and /api/notifications/mail; and 404 for both tenants' own POST /api/approvals/requests and
/requests/{id}/approve, /reject, /recall. No product, test or gate change made.

## Round 3 (serial-30, 2026-12-10): p00 r26's record references used; what p13 changed for the gate's own writes

p00 round 26 is on the integration branch with both missing parts: controls keep each character's class (B), and the generators
understand documented record references and actions on another person's record (A). Merged at 6c5dcd0d (merge 91bf484b).

### Annotations (as p00's record asks)

- `SubmitRequest.RecordId` carries `[ApiRecordReference(KindProperty = "recordType")]` (OpenAPI `x-erp-record-kind-field`).
- `approve` and `reject` carry `.ActsOnAnotherPersonsRecord()`: each own write of a decision is made on a request the tenant's
  other administrator sent just before.
- `recall` is not marked: it is refused to anyone but the sender, so a request another administrator prepared cannot be called back.
- Not annotated: `roleIds`, `userIds` (rule steps) and `ids` (mark notifications read). They are arrays of ids, and the gate reads a
  reference from a leaf's own schema, while the kernel's attribute writes it on the property (the array), so the gates would not see
  it (OpenApiDocument.RecordReferences walks into `items`). Named for p00 below.

### What the first attack run with the annotations found, and the changes

`G1ApprovalsAttackTests` through verify-slot.sh (load about 1.3 at start), 7 m 46 s:

1. **Leak (false positive): `GET /api/notifications/preferences` held tenant B's "marker" `approvals.recalled`**, a notification kind's
   key that every workspace's settings list. Once submissions ran to the end, tenant B had notifications of that kind. A kind's key is
   the product's own code; the gates leave out `ModuleCatalog.ProductKeys`, which take a module's declared catalogues. Change: a module
   now registers its kinds with `module.NotificationKinds(...)` (Notifications contracts), which registers each kind and declares
   their keys as the catalogue `<module>.notificationKinds`; identity (a registration line only), notifications and approvals use it.
   A kind must start with its module's name. Test: `NotificationsTests.Every_kind_of_notification_is_a_product_key_declared_by_the_module_that_sends_it`.
2. **`POST /api/approvals/requests` 409 `approvals.notSubmittable`, and `approve`/`reject` 404.** The gate takes a tenant's records of
   the documented kind one after the other in id order. A gate workspace held 7 hand-made demo requests (2 drafts, 2 approved, 1 rejected,
   2 waiting) and 25 approved history records, so most turns named a record that cannot be sent; the decision's fresh request was then
   not made, and the decision went to an id of nothing (404). Change (seed, gate profile only): `ApprovalsSeeder.InsertGateDraftsAsync`
   puts 400 drafts of AED 5,100 and more (so the rule asks an administrator) before every other demo request in id order. Demo
   workspaces are unchanged. In the second run tenant B made 277 successful own writes in all phases.
3. **`recall` 409 `approvals.notPending`**: the gate's own writes reuse one route value per collection for every action on it
   (TenantActivity.OwnPathAsync memoises it), so the first recall of the administrator's request succeeds and every later one finds it
   called back. Change: a request already called back is answered as it is when its sender calls it back again (no second history line,
   no second notification, the record left as it is), the convention a finished job's cancel already follows (p12: "answered as it is").
   A request approved or rejected first still answers 409, and anyone but the sender still 403 (now checked before the state, so
   a colleague learns nothing about the request's state from the answer). `ApprovalsFlowTests.Only_the_submitter_recalls_a_request_and_the_record_is_released`
   asserted 409 for a second recall; it now asserts the stricter set: 200 with status recalled, the history's length and the approver's
   recall notifications unchanged, the record still a draft, the colleague still refused, and 409 for recalling an approved request.

4. **`POST /api/approvals/requests` 400 `approvalsNoApprover`, now and then (run 3; runs 2 and 4 passed).** A rule the gate's own
   writes create takes the documented example of each field and, for `priority`, the range's lowest value, 1, so it went before the
   workspace's rule (10). Its step names the first role and the first person of the workspace in id order; in a gate workspace those
   are often the Read-only role (roles are made in the same millisecond, so their order is random) and a generated inactive person,
   so nobody can approve and every submission is refused (the product's rule: a step nobody may decide cannot start). Change:
   `priority` documents its default, `ApiExample("100")` (the server and the form both use 100 when it is left out), so a rule made
   from the documented example goes after the workspace's own rules, as a new rule does in the product. The schema already accepts
   the text form (`type: [integer, string]` with its pattern). Run 5 passed; the decision on a request the Arabic administrator sent
   is made under the workspace's rule (any other administrator).

### Screens and p18's design checks (merged in this round)

The full Playwright suite against this branch's stack (b-p13-approvals, port 21300) first failed 12 tests, all p18 design rules
written before p13's screens were on the integration branch:

- The bell's unread count sat 2 px outside the button (clipped-control check): it now sits inside the button's own corner.
- Typed data on Arabic screens (record titles, rule and step names, comments, people's names) is isolated in `bdi`, the element for
  text of unknown direction; the English-words check treats `bdi` as data.
- The home figure "Waiting for my approval" leads to the inbox, whose table is now a `role="grid"` (it already moves by Up and Down).
- The request and sent e-mail panels show their values in read-only fields (the e-mail's text in a read-only box that keeps its
  lines), as the product's other read-only records do; the print check Tabs through an open record's fields.
- Notification settings rendered a second `main` inside the shell's: it is a `section`.
- Top bar: the bell is one more control in the module context. At 1366 px in Arabic the palette field cut its text (189 px needed,
  160 px left), and at phone width the working company's label shrank to 6 px. styles.css: up to 1700 px the workspace's name
  (whole on the status line) takes at most 80 px, which gives back more than the bell takes; on a phone the bar leaves the
  workspace name to the status line, and the bell takes 28 px. Two tries were not enough: the palette field keeping
  `min-width: max-content` above 960 px made the working company's one-click chips wrap out of sight at 1600 px, and a 96 px cap
  only up to 1560 px left the comparison harness's switch-company driver (p02, at 1600 px) unable to click DEMO-MFG.

### Missing in p00's machinery (described, not written here)

- A reference documented on an array of ids (`roleIds`, `userIds`, `ids`) is not read: `[ApiRecordReference("identity.roles")]` on an
  `IReadOnlyList<Guid>` puts `x-erp-record-kind` on the array schema, and `RecordReferences` takes the `items` leaf. Reading the
  extension from the array's schema for its items (or the kernel writing it on `items`) would let phase 3b send tenant B's roles,
  people and notifications in these lists.
- A one-time action on one's own record (recall) has no fresh-record path like `ActsOnAnotherPersonsRecord` has; p13 answers a repeat
  as it is instead, but an action whose repeat must stay a conflict could not pass the own-write check.
- A consumable reference pool: records are taken in turn from the snapshot, so any kind whose records leave a "can be named" state when
  used depends on the seed holding enough of them in front (p13: 400 drafts).

### Processor time

The 400 drafts per gate workspace are one EF insert per tenant (under a second). Registering kinds as a catalogue adds 7 product keys.
The recall change is a comparison. The approvals attack took about the same wall time as round 2 (7 m 40 s here against 5 m in round 2,
at a higher load of 14 to 21 from other runs); its own write phase now runs the submission, decision and recall handlers to the end.

### Round 3 targeted runs at 9086adb3 (after the 2026-12-10 WSL stop; Debug build, through verify-slot.sh)

- `G1ApprovalsAttackTests`: 1 of 1 passed, 6 m 20 s wall, 760 s user + 189 s system, load about 4.
- `G1HttpIsolationTests` as `./erp verify` runs it (four shares in separate processes with `ERP_GATE_SHARD_DIR`, then the
  judge): every share and the judge passed. Shares 2, 0, 1, 3 took 2,936 s, 4,164 s, 4,394 s and 5,752 s wall
  (user + system 4,726 s, 6,295 s, 7,535 s, 6,816 s; peak 3.4 to 4.7 GB each); judge 16 s. 96 m wall in all, load 2 to 23
  (other builders working). Release-build processor time in an alone verify is not measured here.

## Round 3, integration fix 1 (serial-30, 2026-12-11): the processor time p13 adds to the gates

The integrator's alone verify of p13 r3 merged with the integration branch at 8a44103e (merge 94c1f006, slot taken
2026-12-11T09:27:57Z, kept folder `.verify-failed/20261211T115948Z-2051588`) passed every test (dotnet 1,385, web unit 943,
e2e 231, compare 513, build 38) and failed only `verify.cpuSeconds`: 45,781 s against 33,400 s, over the +3,500 s allowed to a
new piece's first integration by 8,881 s. This fixer's merge (160da33a) has the same tree as 94c1f006.

### Where the time went (dotnet test groups, processor seconds)

Compared with the alone run of the integration branch just before (p14 r9's, `.verify-failed/20261211T071348Z-1408316`,
same gate code, no p13): dotnet 27,656 s to 41,148 s (+13,492).

| Group | without p13 | with p13 | added |
|---|---|---|---|
| G1 HTTP shares 0 to 3 | 16,096 | 25,173 | +9,077 |
| gates-rest | 5,439 | 8,310 | +2,871 |
| self-http | 3,278 | 4,329 | +1,052 |
| non-interference shares, list volume, self-company, the rest | 2,016 | 2,366 | +350 |

G1 HTTP attack counters summed over the four shares: endpoints attacked 307 to 395 (+88), tenant A requests 2,396,127 to
3,891,480 (+62 %), SQL statements observed 48.0 M to 77.9 M (+62 %); processor time rose in step with the requests (+56 %).
Tenant B's attack values: sampled ids 152 to 209, probe values 125 to 162, text values 457 to 565, all ids 4,759 to 7,055.

### Why: the gate cost is endpoints times values

p00's attack sends each probe value through each of 12 undocumented query names, with a control, in English and Arabic, on every
endpoint (`2|query:<name>` kinds: 1,008,121 requests without p13, 1,656,418 with it, 60 % of the phase-2 requests), and sends
five ids of every tenant table wherever an id goes (`VictimValues.IdSample`). The probe has one id per tenant table and one value
per text column that holds tenant-B-only text (`VictimValues.ReadAsync`). So p13 raises the cost twice:

1. Its 88 new endpoints (32 of its own routes; the rest are the kernel's per-registration routes: ten list-view routes and a
   printed list for each of its five registered lists, the attachments routes of its records, and the like) are each attacked
   with the whole probe: a typical `GET .../{id}` costs 10,583 requests now. That is about 0.8 M requests, roughly 4,800 s.
2. Its 12 tenant tables and their text columns add 37 probe values and 57 sampled ids, and every one of the 307 earlier
   endpoints is attacked with them too: a typical `GET .../{id}` of another module went from 8,184 to 10,583 requests
   (+29 %). That is about 0.7 M requests, roughly 4,300 s.

gates-rest and self-http grow the same way: G1ApprovalsAttackTests (new, about 900 s) and the import/export, attachments,
G2 report and permission gates that walk every endpoint, list and tenant table.

### What p13 cannot cut without weakening something

The 8,881 s would have to come from fewer endpoints, fewer tenant tables or text columns, or less of the attack, and every
one of those is either a product cut or a weaker gate:

- The endpoints are the piece's spec (rules, steps by role or person, delegations, submit/approve/reject/recall, inbox,
  notifications, preferences, the demo record) and the kernel's routes that come with any registered list or record.
  Dropping a registered list removes its saved views, print and export from the screen.
- The tables are the approval engine's records (rules, steps, step approvers, requests, request steps, tasks, history,
  delegations, the demo record, notifications, preferences, sent e-mails). Folding them into JSON columns would hide their text
  from the gate's value reader (it reads text columns only): that only moves values out of the gate's sight (rule 9).
- Making the gate seed's text the same in both tenants would remove tenant-B-only values from the attack: weaker data.
- G1ApprovalsAttackTests and its ratchet line `g1.approvalsEndpointsAttacked` stay.
- The 400 gate drafts (`ApprovalsSeeder.GateDrafts`) touch neither the probe nor the sampled ids (five ids per table whatever
  its size); they add to all ids (markers) and to the rows the list judge walks. Cutting them saves a few hundred seconds at
  most and brings back the `approvals.notSubmittable` refusals that round 3 fixed. Left as it is.

No code was changed in this fix, so no gate or test was re-run (the tree equals the one the integrator's alone verify passed).

### What it needs (outside p13)

- An owner decision on the processor-time maximum for p13's first integration (about 45,800 s against the 36,900 s the
  current rule allows), or
- a p00 gate-cost round: the cost grows with endpoints times tables, so every later module (p15, p16 and the business
  modules) meets the same wall. For example: the 12 undocumented query names times every probe value on every endpoint
  (60 % of the phase-2 requests) could follow p00 round 15's classes (a name the endpoint never reads answers the same
  whatever its value), as route values and text values already do.

## Round 4, integration fix 1 (serial-31, 2026-12-12): personal addresses and PDF row separation

The integrator's alone verify of merge 4e958e3d (p13 r3 at e2fd0395 into 397e6cac, with its fixes 59b363ca and 5077b461,
both carried here) failed two gate tests in the dotnet stage (log
`verify-integrator-p13-approvals-r4.log`, kept folder `.verify-failed/20261212T105855Z-2224289`).

1. **G2PersonalAddressTests** (new on the integration branch, gate backlog row 31). Four p13 answers gave other people's
   sign-in addresses to a caller without `identity.users.read`.
   - Decision: an address is people data. The approver picker (`approvals.rules.read`), a rule's steps, the stand-in picker
     (`approvals.delegations.manage`) and the stand-ins list (`approvals.delegations.read`) give a person's address only to a
     caller who also holds `identity.users.read`, as the audit log's people picker does (`Rules/PeopleShown.cs`). Without it,
     a picker search finds people by name only: an address search would tell the caller whose address it is.
     `DelegationRow.toUserEmail` is now nullable (the screens did not show it; the pickers already showed an address only
     when one is given).
   - The sent e-mail log (`notifications.mail.inspect`, GET /api/notifications/mail and its list print) keeps each message's
     recipient: who a message went to is what a delivery check reads, and no read permission opens that log (it holds
     one-time set-up codes; of the seeded roles only Administrator holds it). Reviewed in
     `tests/Gates/personal-address-readers.txt` with that reason, as the piece's own entry.
2. **G2ReportDataTests**: the Arabic PDF of `approvals.demo` printed '10001'. Cause (seen in the PDF's page text): the PDF
   renderer (`Reports/Pdf/PdfReportRenderer.cs`, p06's code) wrote a space after every cell of a row except the last, so the
   last cell ran into the first cell of the next row. An Arabic page writes its first column last, so the title
   'Safety helmets 1000' and the next row's date '12/09/2026' read as '100012/09/2026'; in English a date ran into the next
   row's title. Every cell with text now ends with a space. Outside p13, fixed minimally; the new theory
   `PdfCellSeparationTests.The_last_cell_of_a_row_and_the_first_cell_of_the_next_do_not_run_together` fails without it in
   both languages.

Targeted runs (fixer, quiet machine, load about 1 to 3): G2PersonalAddressTests and G2ReportDataTests 5 of 5 passed
(11 min 47 s wall); every Rules gate plus the gate classes that read tests/Gates/ (G1TenantSourceTests, G1ClientStateTests,
AuditGateTests, G2PermissionTests, the write-set classes and the rest) 185 of 185 (6 min 23 s); Erp.Modules.Reports.Tests
69 of 69; Erp.Modules.Approvals.Tests 11 of 11; web unit 967 of 967, tsc, string and accessibility checks; Playwright
approvals.spec.ts and sign-in.spec.ts (with the chromium-alone client-isolation project) 26 of 26 on a private stack.
No full verify (the integrator's alone run does that).
Processor time this fix adds: none measurable (one space glyph per PDF row; one permission check per approvals answer).
