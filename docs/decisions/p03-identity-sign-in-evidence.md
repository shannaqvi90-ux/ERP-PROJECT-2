# p03-identity: whose sign-in attempt it was, from the attempt alone (round 17)

## The fault (critic p03 round 16, a release blocker under CLAUDE.md rule 1)

E-mail addresses are unique inside a workspace, not across workspaces. Round 16 fixed round 15's
leak (a correct sign-in to workspace B wrote a 'failed' row, with B's time, address and browser,
into every other workspace's account with the same e-mail) by recording a failure that matched no
password only when exactly one account had the address, and in no account when several had it.

That asymmetry was itself a cross-workspace oracle. Tenant A invites a user with any outsider's
e-mail (no proof of ownership is needed), fails one sign-in at it, and reads its own user's
sign-in history: a 'failed' row means the address has no account anywhere else; no row means it
has one in another workspace. The critic confirmed it 4/4 and 5/5 on the demo.

A second channel of the same kind, found while checking every per-e-mail path: the sign-in works
out the typed password under each account's salt (PBKDF2-SHA512, 210,000 iterations, about 46 ms
each on this machine). That was done one account after another, so a wrong password at an address
held in two workspaces took about 46 ms longer to answer than at an address held in one. Tenant A
could time its own failed sign-in and learn the same thing.

## The rule now

Nothing tenant A can observe about its own user may depend on whether another workspace has the
address. So whose attempt it was is decided only from what the attempt itself carries for each
account, in this order (`IdentitySql.SignInEvidenceUp`, migration `20261212060100_SignInEvidence`):

1. The accounts whose stored hash equals one of the proofs. The person knew that password, so the
   attempt is theirs, whatever its outcome (signed in, paused, deactivated, an expired set-up code).
   An attempt that matched therefore writes nothing for the address in any other workspace (round
   15's guarantee, kept).
2. Else, when the request names a workspace (`workspace`, its code): that workspace's account, or
   no account when that workspace has none with the address.
3. Else the accounts on which the client is a browser known there: a device source (`device:<id>`,
   the signed device cookie) that signed in to that account before, or one the account let in with
   its device code.
4. Else nothing tells whose attempt it was, and it is recorded in every account with the address,
   the same whether one workspace has it or several.

Each condition depends only on the attempt and on the one account it is checked against. The only
ways a row in A's account can depend on another workspace's account are its password (rule 1) and
a browser that signed in to it (rule 3). Tenant A can produce neither for an account it does not
own, so nothing A does can make its own history differ by whether the address exists elsewhere.

The proofs are now worked out side by side (`SignInService.ProveAll`): each challenge after the
first on a thread of its own, the first on the request's thread. The answer takes as long as one
derivation whatever the number of accounts. The processor time is unchanged. Answers, pauses and
the counted failures (`identity.sign_in_failures`, keyed by address and client) are unchanged, so
`G1SignInThrottleTests`' uniform answers and pauses hold as before.

## Why not the other ways

- **Record in no account when nothing tells whose it was.** This also removes the oracle. But an
  administrator would then never see failed attempts, or the paused clients computed from them
  (`UserEndpoints.PausedAsync`), for anyone signing in from a browser that has not signed in
  before. That covers an invitee who mistypes the set-up code and an attacker guessing a
  password. The admin's Unblock and device-approval flows depend on those rows
  (`AuthTests.Five_failures_pause_that_client...`, e2e `sign-in.spec.ts`). Those tests would have
  to give way, and CLAUDE.md rule 9 forbids that.
- **Record only in the single account, or blank the client's address and browser when several
  accounts have it.** Any difference keyed on the number of accounts is the oracle again.
- **A pre-hash under one salt per address, so one derivation tests every account.** This changes
  the stored format. Existing hashes, and the demo's 100,000 users seeded under one hash, would
  keep the old timing until each person signs in again, so it does not close the channel.

## What tenant A still sees, and why it is not a leak of B

Under rule 4, a wrong password typed with no workspace named, from a browser known on no account,
is recorded in every account with the address. If B's user mistypes their password in a new
browser, A's account with B's user's address gets that 'failed' row, just as it would for anyone
else who typed that address and a wrong password. Nothing in the attempt says it was meant for B
rather than A, and A's own user's sign-in identifier was tried. This is what the round 16 critic
suggested ("always record a failed row in every account that holds the address, as before"), and
what the lead's note keeps from round 16 ("an attempt that matched writes nothing for that e-mail
in other workspaces"). B's user's own browser (rule 3), any attempt naming B (rule 2) and every
right password (rule 1) leave nothing in A.

## Named workspace: how the code is read

Round 16 declined rule 2 because turning a code into a tenant before any tenant is bound needs
another module's table. The tenancy module now publishes `tenancy.bound_workspace_code()`
(`TenancySql.BoundWorkspaceCode`, migration `20261212060000_BoundWorkspaceCode`). It is an
invoker-rights SQL function that returns the code of the workspace the unit of work is bound to.
It reads the one row of `tenancy.tenants` that row-level security shows the bound tenant, and
nothing when no tenant is bound. The resolver role `erp_auth` may execute it and read only the
`id` and `code` columns. The sign-in function already binds each account's own tenant while it
looks at that account. It calls the function then, so it compares the named code with that
account's own workspace and never looks up a code across workspaces. This is tenancy's published
contract, not a read of its tables from identity code.

## Tests and gates (gates first)

- `G1SignInThrottleTests.What_a_workspace_sees_of_its_user_with_an_outside_email_is_the_same_whether_or_not_another_workspace_has_the_address`
  (new). Tenant A invites users at two outside addresses: one no workspace has, and one workspace
  B has with a history and a known browser of its own. A then runs the same script against each
  and compares everything it can observe:
  - the answers (status, code, words, language, Retry-After, response header names, time left) to
    wrong passwords with no workspace, naming A, naming B, in Arabic, until paused, and to the
    right set-up code while paused and afterwards;
  - its user's sign-in history (rows, outcomes, clients, address kinds, devices, paused clients);
  - the user record, its audit history, the user search;
  - the answers to letting a device in, allowing sign-in again, a new set-up code and deleting;
  - the time a wrong password takes. This is the median of 21 alternating pairs, each from a fresh
    client, and the tolerance is the larger of 15 ms and a quarter of the typical answer.

  The throttle environment now hashes at the product's own cost (210,000 iterations), not the
  suites' cheap 10,000, so the timing is judged at the cost an attacker meets.
- `G1SignInThrottleTests.The_outside_address_check_catches_a_history_that_depends_on_how_many_workspaces_have_the_address`
  (new, a planted fault that runs on every verify). It replaces the environment's sign-in function
  with the round 16 rule (`ELSE cardinality(v_rec_t) = 1`), requires the check above to fail on
  the history, then puts the reviewed function back.
- `A_sign_in_to_one_workspace_leaves_no_trace_in_another_workspaces_account_with_the_same_email`
  (round 16's test, adjusted to the rule). B's user's attempts now name workspace B, come from B's
  user's own known browser, or carry the right password. These are rules 1 to 3, and A must see no
  row from any of them. The new loop from the known browser adds a check that rule 3 attributes and
  pauses as its own client. Round 16's version also had wrong passwords from clients known
  nowhere, with no workspace named, and required A to see nothing of them. With round 16's rule
  that requirement and the single-account history can only both hold through the oracle above, so
  those lines now name workspace B (one wrong password from a second client, and the half of the
  paused loop that named no workspace). Rule 4's behaviour is held by the new test, which requires
  A's view to be identical either way.
- Planted by hand once (not kept): `ProveAll` back to deriving one challenge after another. See
  "Plant results" below.

## Plant results

Targeted run on 2026-12-12, at a load of about 18:

- Reviewed code: all 8 `G1SignInThrottleTests` pass. The timing check measured a median paired
  difference of 0.0 ms, against a typical answer of 54.1 ms and a tolerance of 15 ms.
- `ProveAll` planted back to one derivation after another: the outside-address check fails with
  "answered 50.0 ms apart (median of 21 pairs; tolerance 15.0 ms, typical answer 51.2 ms)". Every
  pair showed about 51 ms against about 100 ms.
- The round 16 rule planted into the database function: caught on every run by the kept self-test
  `The_outside_address_check_catches_a_history_that_depends_on_how_many_workspaces_have_the_address`.
  A's history lists 10 rows for the address no other workspace has and fewer where B has it.

## Processor time this round adds

The throttle class now hashes at full cost. That is about 44 ms more per sign-in or password set
in that one class, for roughly 400 sign-ins, so about 20 s of processor time, plus about 15 s for
the two new tests. Production sign-in costs the same processor time as before; only the wall time
at addresses held in several workspaces falls.
