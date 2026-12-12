# p03-identity: whose sign-in history an attempt is written to

> Superseded in part by `p03-identity-sign-in-evidence.md` (round 17): rule 2 below (record only
> when exactly one account has the address) was itself a cross-workspace oracle (critic p03 round 16).
> Whose attempt it was is now decided from the attempt alone, and a workspace named is honoured.

Date: 2026-12-10 (round 16, serial-30). Status: accepted.

## Problem (critic p03 round 15, BLOCKED under CLAUDE.md rule 1)

E-mail addresses are unique inside a workspace, not across workspaces. The reviewed
`identity.verify_sign_in` checked a typed password against every account with the address, and
for each account whose stored hash did not match it inserted a `failed` row into that account's
sign-in history, with the client's IP address and browser string, under that account's tenant.
It did so even when another workspace's account matched.

So tenant A could add a user with an outsider's address (a plain invitation, no password known)
and from then on read, in its own sign-in history, every sign-in that person made to their own
workspace B: the exact time, the IP address and the browser. It showed as a false "Wrong
password", and A could no longer delete its own user ("has signed in").

## Decision

An attempt is written only into the sign-in history of the account it was:

1. An account whose stored hash equals one of the proofs. The person knew that account's
   password, so the attempt is theirs, whatever its outcome (signed in, paused, deactivated, an
   expired set-up code).
2. If no account's password matched: the one account with the address, if only one has it.
3. Otherwise (the address is in several workspaces and no password matched): no history row.

Nothing else changes. The answers, the pause and the counted failures (`identity.sign_in_failures`,
keyed by address and client, holding no tenant) are exactly as before. So
`G1SignInThrottleTests` still finds every answer alike whether or not, and wherever, an account
has the address. A pause still stops a client that fails at an address held in several
workspaces. Implemented as migration `20261210090000_SignInAttribution`
(`IdentitySql.SignInAttributionUp`): the same ten-argument function, with its writes deferred
until every account has been looked at.

The administrator's view of a pause (`UserEndpoints.PausedAsync`) is computed from the
account's own history rows. A sign-in to another workspace therefore no longer shows a pause
on this account either.

## Why not "record the failure in the workspace the request named"

The critic suggested this for an attempt that matched nothing. A request names a workspace by
its code (`workspace`). Turning a code into a tenant before any tenant is bound needs one of
two things:
- a lookup across workspaces that the identity module does not own (`tenancy.tenants`, which
  is another module's table, CLAUDE.md "never its tables"); or
- a new reviewed unbound function in the tenancy module.

The application must not learn the tenants of accounts whose password did not match. Doing so
is the cross-workspace existence oracle that the gates catch (plant L of round 15).

Rule 3 is the stricter choice: an attempt nobody can attribute goes nowhere. What this costs:
while an address is in two workspaces, a wrong password that matches neither is in neither
history. It is still counted towards the pause, so throttling is unchanged. If the owner wants
those failures shown, the follow-up is a tenancy-owned reviewed lookup of a workspace code.
That lookup would get its own G1 review entry.

## Other per-e-mail loops checked

`verify_sign_in` is the only code path that reads accounts by e-mail across workspaces. The
reviewed unbound functions are exactly `verify_sign_in` and `resolve_session`
(`tests/Gates/security-definer-allowlist.txt`).

The following all run bound to one tenant and touch only that tenant's user:
- password reset and invitations (`UserEndpoints`);
- device approvals (`DeviceApprovalEndpoints`, `/api/identity/me/devices/approve`);
- unblock (`sign_in_unblocked_at`).

The trusted-device cookie (`TrustedDevices`) is per e-mail. It only changes which client an
attempt counts as, never which history it is written to.

## Gate

`G1SignInThrottleTests.A_sign_in_to_one_workspace_leaves_no_trace_in_another_workspaces_account_with_the_same_email`:
- B's user signs in right and wrong, with and without naming workspace B, from their own
  client, another client and a shared address, until paused, and once more while paused.
- Tenant A's invited account with the same e-mail must then hold:
  - no history row through the API, and no pause;
  - no row in the database for its user or with B's browser marker.
- A's invitee must still sign in with the set-up code, and A must still be able to delete its
  user.
- B's own history must keep B's three sign-ins.
- With the address in B alone, B's failures are recorded as before.

Planted the old function back (`SignInAttributionUp` creating `DeviceApprovalFunction`): the
test fails with `Expected: 0, Actual: 12`.

## First sign-in in the person's language (p00 round 26 critic)

The 409 `auth.passwordChangeRequired` now carries `language`, the account's own language (en or
ar). It is sent only after the password or set-up code is proven, so it reveals nothing to
anyone who does not hold the account. The sign-in screen switches to that language before it
shows the new-password step: an Arabic owner on an English browser gets the step in Arabic,
right to left, with the focus in the new-password field. Covered by:
- `UserLifecycleTests` (the 409 names the language, and a failure names none);
- two vitest tests in `screens.test.tsx` (a plant without the switch fails);
- the e2e test in `identity.spec.ts`: "an Arabic-speaking person's first sign-in on an English
  browser chooses the new password in Arabic, right to left".

## Processor time this round adds

- One gate test: about 3 s, on the throttle fixture that already exists.
- One e2e test: about 5 s.
- Two vitest tests: about 0.1 s.
- One extra assertion pair in `UserLifecycleTests`.

The migration adds no measurable cost. The function does the same reads and at most as many
writes as before.

## Integration fix (round 16): the status cell on A4 paper

The first alone verify of this round's merge (integrator, slot taken 2026-12-10T15:16:28Z;
dotnet 27,626.5 s, web 3,230.1 s, e2e 682.4 s of processor time, about 31,539 s in all, load 2 to
28) failed one test: `print-paper.spec.ts:297` in Arabic, `cut (67 > 64): list-cell type-boolean
"غير نشط"`. This round makes the users list's e-mail column wide (share 2.2, not 1.4), and on
paper the columns share the A4 width by their shares alone (kernel `lists.css` @media print), so
the Status column dropped to 64 px. The status cell (`.id-status`, the users screen's own
renderer) was `nowrap` so its badges stay whole at the list's edge on screen, which opted it out
of the kernel's paper rule that a long value wraps; the Arabic "inactive" badge needs 67 px.

Fix, in identity's own CSS: on paper (`@media print`) the status cell wraps, badges one under the
other and a badge's words inside it, each word whole. The screen is unchanged, the e-mail column
stays wide, and the kernel's print shares are not touched (other lists' printouts stay as they
are). Rejected: narrowing a wide column on paper (kernel machinery, changes every list with a wide
column) and a fixed paper minimum for boolean columns (labels are module-specific; the status
cell can hold two badges).

Proof on a fresh stack (b-p03-identity, 2,000 users, 2 worker sets): the Arabic users list at the
A4 width under print media gives the inactive row's cell 64/64 with the fix (two lines, 44 px
high) and 67/64 with the old `nowrap` rule put back by a style tag (the failure exactly).
`print-paper.spec.ts` 11 of 11, `identity.spec.ts` + `sign-in.spec.ts` + `print-paper.spec.ts`
36 of 36, web unit tests 883 of 883. Processor time added: none measurable (CSS only).
