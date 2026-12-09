# p03 identity: the sign-in history's actions are gated for who is offered them (round 15)

## Problem

Critic p03 rounds 13 and 14 (BLOCKED, gate-backlog row 1, 'uncovered surface'): the user's Sign-in history tab offers
'Let a device sign in' (a device code field, 'Let it in' and the palette command identity.users.approveDevice) and
'Allow sign-in again' (button and command identity.users.unblock). The product shows them only when the signed-in user may
change the user (identity.users.update, and the user within their own access) and the server answers 403 to anyone else, but no
gate checked the negative case: removing `canUnblock &&` from `canApprove` (UserPanel.tsx HistoryTab) offered the form and the
command to someone who may only read the history, and every web unit, sweep and e2e test passed.

## Decision

1. Web unit gate, `screens.test.tsx`, block "the sign-in history offers its server-guarded actions only to those the server
   lets do them": two history states (paused on a shared gateway; a device let in and waiting), six viewers each:
   - a sign-in auditor (identity.users.read, identity.roles.read, identity.signIns.read): nothing;
   - a password desk (the same plus identity.users.resetPassword): Reset password only;
   - a user remover (plus identity.users.delete) on someone who signed in: nothing;
   - someone holding every identity permission, on a user whose role grants more than they hold: nothing;
   - the same, on a user the server refuses for them (they also work in another company): nothing;
   - the control, an administrator within their own access: the form, Allow sign-in again (when paused), Reset password,
     Sign out everywhere and an editable Active box.
   For each it checks the device form, its field and 'Let it in', 'Allow sign-in again', the palette's "On this screen" entries
   'Let a device sign in…', 'Allow sign-in again', 'Reset password…', 'Sign out everywhere' and 'Delete user' (queried by
   name in the palette, Ctrl+K), that each button and its command come and go together, the palette's module action
   'Allow a user to sign in again' exactly when identity.users.update is held, the Active box (deactivating) on Details,
   the shared-address advice (below), and that looking writes nothing.
2. Plant self-test (`web/scripts/identity-plant-self-test.mjs`): 13 more plants, each required to be caught: the critic's exact
   plant (U-approve), the form alone, the approve command alone, the unblock button alone, its command alone, the tab given the
   read permission instead of the right to change, `unblock` without the beyond-own check, the Reset, Sign out and Delete
   commands of the history tab without their checks, Sign out and Reset without the beyond-own check, and the details editable
   with users.read. 26 plants, all caught. These plants run the gate's history block alone (`-t`): a failing block fails the
   whole gate as surely, and the unplanted control still runs the whole file first.
3. End to end (`tests/e2e/specs/sign-in.spec.ts`): an administrator creates a user and a 'Sign-in auditor' role and user; a
   script behind the shared gateway pauses the user; the auditor opens the user's history in their own browser: the pause and
   the read-only advice are shown, no device form, field, 'Let it in' or 'Allow sign-in again', and the palette (open and
   answering) offers neither command; the server answers 403 to the auditor's approve and unblock. The administrator is then
   offered the form, the button and the command (the control).
4. The shared-address advice said "enter the device code their sign-in screen shows below" also to viewers with no form below
   (critic r13, screenshot 11). Such viewers now read `identity.history.sharedHintRead` (English and Arabic): someone who may
   change this user can let one device in with its code, or give the person a new set-up code.

## Processor time

12 web unit tests (about 20 s of test time), 13 plants on the history block (the whole self-test took 266 processor seconds at
load 20 on this machine, most of it the 13 earlier plants), one e2e test (about 10 s). Estimate: under 300 s per verify.
