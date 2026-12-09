# p03 identity: files of users and roles follow identity's own record rules (round 15)

Refers to and tightens docs/decisions/p11-attachments-record-write-rules.md.

## Problem

Critic p11-attachments round 5 (WIN, but a real G2 permission fault, routed to p03): a clerk holding identity.users.update and
identity.roles.update in every company is refused a change of the Administrator's account (`identity.userBeyondOwn`), of the
Administrator system role (`identity.systemRole`) and of the Company manager role (`identity.roleBeyondOwn`), yet added and
deleted files on all three. p11's record said the takeover part of the user rule did not apply to files and roles took no
extra rule; that left the record's own refusals out of its files.

## Decision

A file is part of its record (p11's rule), so identity registers its own record rules as the `writeRule` of both kinds through
`AttachmentEntities.For` (the extension point p11 built). `Erp.Modules.Identity.IdentityFileRules`:

- Users: exactly the user edit's rule, `UserAccess.RefusalAsync` with the caller's grants: a user holding roles in, or working
  in, a company the caller does not work in (`identity.userBeyondOwnCompanies`, `identity.userWorksBeyondOwnCompanies`), or
  holding any permission the caller does not hold where the user holds it (`identity.userBeyondOwn`). The caller's own record
  stays theirs (the edit allows a user to change their own name and language; their files likewise).
- Roles: the role edit's rule: only someone who holds everything the role grants in every company (`identity.roleBeyondOwn`).
  A system role's name and permissions are maintained by the platform and no one edits them (`identity.systemRole` for its
  PUT and DELETE). Its files are not its definition: a document about who holds the Administrator role is a fair thing to keep
  on it, so they are changed only by someone holding everything the role grants (the workspace's administrators), and anyone
  else is refused with the code the role's edit answers them, `identity.systemRole`. (Refusing the administrator as well was
  tried first in this round: the shared G1 attack (`TenantActivity.OwnPathAsync`, p00's) takes the first role id that answers
  a read as the record of tenant B's own file writes, which is the Administrator role, and requires those writes to succeed;
  it also left the seeded files on that role undeletable.) `identity.cannotChangeOwnAccess` is not applied: it refuses a change
  of a role's permissions by someone who holds it, and a file changes no permission (the role's rename is allowed to them too).

The attachments endpoints already ask `WriteRefusal` before an upload reads its body and before a delete, answer 403 with the
rule's code (English and Arabic text exists for each code in identity's resources), and the files list's `canChange` follows the
same rule, so the screen offers Add files and Delete only where the record may be changed.

The attachments isolation probe, the write-set gate's other kinds and `EveryKindTests` keep taking the first record of a list
(the administrator may change every first record). The write-set gate's theory
(`AttachmentsWriteSetTests.Attaching_and_deleting_a_file_of_any_other_kind_write_only_the_file_row`) attaches as a user holding
exactly the kind's update permission: for users it now attaches to a user holding no role, and for roles to a role granting only
identity.roles.update, both within that holder's reach (the first user and the first role grant more than that holder holds).

## Gates

- `AttachmentsWriteSetTests.Files_of_users_and_roles_follow_identitys_own_record_rules` (G2, the same environment, no new
  fixture): the clerk (identity.users.read/update, identity.roles.read/update everywhere) is first shown refused by each record's
  own PUT with the code (not blind), then refused upload and delete of the administrator's file with the same code on the
  Administrator's account, a user holding the Company manager role, the Administrator system role (its seeded file) and the
  Company manager role; the list says canChange=false, the kept file is still there, and the audit trail shows no attachments
  row. Controls: the clerk attaches and deletes on a user holding no role, a user whose role grants only what the clerk holds,
  the clerk's own account and a role within the clerk's grants; the administrator does so on each refused record, the
  Administrator system role included. Ratchet minimum `g2.attachmentIdentityRuleChecks` 40.
- Plants run on this branch: (1) the role rule removed (`writeRule: null` for roles): the test fails (201 and 204 where 403
  identity.systemRole and identity.roleBeyondOwn were expected); (2) the user rule removed: the new test and the existing
  workspace-scope test fail (201 and 204 where 403 identity.userBeyondOwn and identity.userWorksBeyondOwnCompanies were expected).

## Processor time

Two facts in the existing gate environment (about 3 s of test time, 40 checks over HTTP) and one more GrantQueries read per users or roles file request. A few seconds per verify.
