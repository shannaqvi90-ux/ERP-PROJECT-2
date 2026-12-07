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
- Roles: exactly the role edit's rule: a system role is maintained by the platform (`identity.systemRole`, for everyone,
  the administrator included, as for its PUT and DELETE); any other role only by someone who holds everything it grants in
  every company (`identity.roleBeyondOwn`). `identity.cannotChangeOwnAccess` is not applied: it refuses a change of a role's
  permissions by someone who holds it, and a file changes no permission (the role's rename is allowed to them too).

The attachments endpoints already ask `WriteRefusal` before an upload reads its body and before a delete, answer 403 with the
rule's code (English and Arabic text exists for each code in identity's resources), and the files list's `canChange` follows the
same rule, so the screen offers Add files and Delete only where the record may be changed.

Consequences:

- The seeded files on the Administrator system role (the attachments seeder gives the first role by name its files) can no
  longer be removed by anyone, as the role itself cannot be changed.
- The attachments isolation probe (`AttachmentsIsolationProbe`, p11's) attached the attacker's own file to the first record of
  each list; the roles list shows the system role first. The probe now takes the first record on that page whose files list
  says canChange (else the first, which fails as before). `EveryKindTests` does the same and fails when the first page has no
  record the administrator may change.
- The write-set gate (`AttachmentsWriteSetTests.Attaching_and_deleting_a_file_of_any_other_kind_write_only_the_file_row`)
  attaches as a user holding exactly the kind's update permission. For users it now attaches to a user holding no role, and for
  roles to a role granting only identity.roles.update: within that holder's reach. The other kinds keep the first record.

## Gates

- `AttachmentsWriteSetTests.Files_of_users_and_roles_follow_identitys_own_record_rules` (G2, the same environment, no new
  fixture): the clerk (identity.users.read/update, identity.roles.read/update everywhere) is first shown refused by each record's
  own PUT with the code (not blind), then refused upload and delete of the administrator's file with the same code on the
  Administrator's account, a user holding the Company manager role, the Administrator system role (its seeded file) and the
  Company manager role; the list says canChange=false, the kept file is still there, and the audit trail shows no attachments
  row. Controls: the clerk attaches and deletes on a user holding no role, a user whose role grants only what the clerk holds,
  the clerk's own account and a role within the clerk's grants; the administrator does so on each refused record except the
  system role. Ratchet minimum `g2.attachmentIdentityRuleChecks` 37.
- `AttachmentsWriteSetTests.No_one_changes_the_files_of_a_system_role`: the administrator is refused (403 identity.systemRole)
  adding a file to, and deleting the seeded file of, the Administrator system role, and its list says canChange=false.
- Plants run on this branch: (1) the role rule removed (`writeRule: null` for roles): both tests fail (201 and 204 where 403
  identity.systemRole and identity.roleBeyondOwn were expected); (2) the user rule removed: the new test and the existing
  workspace-scope test fail (201 and 204 where 403 identity.userBeyondOwn and identity.userWorksBeyondOwnCompanies were expected).

## Processor time

Two facts in the existing gate environment (about 3 s of test time, 37 checks over HTTP), the probe's extra files-list read per
kind (one to two requests each), and one more GrantQueries read per users or roles file request. A few seconds per verify.
