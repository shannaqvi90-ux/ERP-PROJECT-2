# p13 approvals: two modules, one contract any record kind plugs into

Date: 2026-11-25. Piece: p13-approvals (round 1). Status: accepted.

## Context

The piece asks for approval flows (rules per kind of record with conditions, steps in sequence or in
parallel, approvers by role or by name, delegation while away, submit/approve/reject/recall, an inbox, a
lock while pending, audit) and, since owner decision 2026-11-12 (needs-human #44), a shared notification
service used by approvals, invitations and password resets. CLAUDE.md fixes the shape: a modular monolith where
a module reaches another only through its public contracts.

## Decision

1. **Two modules.** `notifications` (schema `notifications`) knows nothing of approvals; `approvals` (schema
   `approvals`) sends through `INotifications`. Identity registers two notification kinds and calls the service
   when an invitation or a password reset makes a one-time set-up code (two `SendAsync` calls and a registration;
   nothing else of identity changed except two additive contract members, below).
2. **The contract** (`Erp.Modules.Approvals.Contracts`). A module makes a kind of record approvable with
   `services.AddApprovable<THandler>(new ApprovableType(key, labelKey, submitPermission, readPermission, route, hasAmount))`.
   The handler (`IApprovableRecords`) reads the record's title and amount for routing (`FindAsync`) and applies the
   outcome to the record's own table (`ApplyOutcomeAsync`: pending, approved, rejected, recalled). Approvals never
   touches another module's table. `IApprovals` gives `IsLockedAsync`/`EnsureUnlockedAsync` (the lock) and
   `SubmitAsync`. The demo kind (`approvals.demo_requests`, a purchase request with an amount) is the first user of the
   contract and is written exactly as a business module would write its own.
3. **Rules.** `rules` (name, kind of record, priority, condition `always | amountAtLeast | amountAbove`, threshold in the
   workspace's base currency), `rule_steps` (position, mode `any` = one approval completes the step, `all` = every approver, in
   parallel), `rule_approvers` (a role or a person). The first enabled rule, by priority, whose condition the record meets
   applies; with none the record is approved at once and the history says why (`autoApproved`). The threshold is a rule parameter,
   stored as `threshold_value` and `threshold_currency` (not a `*_amount` column: it is not a transaction amount, and the
   money gate asks every `*_amount` for a rate and a base amount). The record's own amount is kept with currency, rate and base
   amount (`Money`, `MoneyMapping`), and the request keeps a copy of those five figures as the record had them when it was sent.
4. **Requests keep their own copy of the steps.** `request_steps` and `request_tasks` are written when the request is sent,
   so editing a rule never changes a request in flight (a changed rule affects the next submission). A role is resolved to
   its people when its step starts, not when the rule is written, so a person who joins the role during the request is asked.
5. **The people asked.** The person who sent the request is never asked (nobody approves their own request) and a person
   without `approvals.requests.decide` is left out. A step with nobody to ask is refused at submission (`approvalsNoApprover`);
   if roles empty out later the step ends the request as rejected with the history line `noApprover`, never as approved.
6. **The lock** is two layers: a partial unique index (`ux_requests_pending`: one pending request per record) and the
   contract's check, which the demo kind makes in its update and delete. The record's own status is `pending` meanwhile.
7. **Concurrency.** Every decision touches the request row, so the row version (`xmin`) makes two decisions at the same
   moment conflict (409 `approvals.changed`) instead of both winning.
8. **Delegation.** `delegations` (from, to, first and last day, on or off, a note). A stand-in sees the requests that wait for
   the person they stand in for, and may decide them; the history says on whose behalf (`on_behalf_of`). It is read at the
   moment of asking, not copied into tasks, so switching it off takes it away at once. Days are UTC days.
9. **Identity's contract grows by additions only**: `UserSummary.Language` (a defaulted last parameter) and four
   directory methods (`GetUsersInRoleAsync`, `GetRolesAsync`, `SearchRolesAsync`, `GetRoleIdsAsync`). They exist because "approver
   by role" needs the people of a role and "messages in the recipient's language" needs their language.

## Alternatives not taken

- One module for both: notifications are shared by modules that do not use approvals.
- Approvers by permission instead of role: the owner asked for roles and named people.
- Copying the approvers into tasks for every step at submission: a role emptied or filled later would be wrong, and a
  stand-in switched off would still hold the tasks.

## Processor time

The seeder adds 100,000 finished requests and as many request steps to the demo (and to a gate workspace at volume) by
the same COPY path the jobs seeder uses, about 4 s on this machine. The tests add two small projects (9 and 4 tests)
and the web adds about 110 unit tests, of which 20 are keyboard sweeps (about 80 s of wall time).
