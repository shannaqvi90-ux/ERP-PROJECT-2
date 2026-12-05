# p11 attachments: a file write follows the record's own write rules (round 5)

## Problem

Critic p11 round 4 (BLOCKED, G2 product fault): the file endpoints checked the record's write permission only as a
session-wide claim. A user holding `tenancy.companies.update` through a role in company X only (reading company Y) was
refused a change of Y's company record (403 `permissionNotHeldInCompany`) but attached files to Y's company record,
branches and number sequences, and deleted Y's seeded files. A user limited to one branch was refused changes of the
company record and its sequences (every branch shares them) but attached files to both. The screen offered Add files and
Delete on an otherwise read-only form.

## Decision

A file is part of its record: adding or deleting one is a change of the record. Every file write asks the record's own
write rules before it touches a byte or a row.

- `Erp.Kernel.Attachments.RecordWriteScope` holds the three rules `ModuleDbContext` already applies to every write of a
  row, as a question that can be asked before a write that is not of that row (the file row has no company column):
  a company-owned row (`ICompanyOwned`) only where the request's permission is held (`ICompanyPermissionScope.PermitsCompany`);
  a row every branch shares (`ICompanyWide`) only by someone who works in every branch of its company; a row every company
  shares (`IWorkspaceWide`) only with the whole workspace. The refusal codes are the kernel's own, each with English and
  Arabic text (`permissionNotHeldInCompany`, `companyNeedsEveryBranch`, `workspaceNeedsEveryCompany`).
- `AttachmentRecordType.WriteRefusal` (additive, optional) answers for one record. `AttachmentEntities.For` always sets it:
  it reads the record through the module's own context and applies the kernel rules, then an optional module rule
  (`writeRule`). Two modules add one:
  - tenancy branches: someone limited to some branches changes only those (`TenancyBranchScope.Allows`);
  - identity users: the company part of the users' own edit rule (`UserAccess.CompanyRefusalAsync`: a user who holds roles
    in, or works in, a company the caller does not work in is not the caller's to change). The takeover part
    (`identity.userBeyondOwn`, the caller must hold everything the user holds) is not applied to files: attaching a
    document to a user does not act on the account (no password, session or access change), and the existing write-set
    gate attaches as a user holding exactly `identity.users.update` to the first user of the list.
  - Roles take no extra rule: a role is defined for the whole workspace (no company column, not `IWorkspaceWide`), and the
    role module's own refusals (`roleBeyondOwn`, `grantBeyondOwn`, `systemRole`) guard what a role grants, which a file
    does not change.
- Contacts are registered by their own constructor without a rule: a contact belongs to the workspace's address book and
  the contacts module's own PUT checks nothing beyond `contacts.contacts.update`. The rule gate lists it as reviewed.
- Upload checks after the record is found (404 first, as before) and before the body is read; delete checks the file's
  record after the file is found. Both answer 403 with the rule's code. The bytes are never stored for a refused upload.
- The list answers `canChange`: the write permission is held in the company the user works in now
  (`ICurrentUser.Has`) and the rules let the user change this record, judged with the write permission's own companies
  (`ICompanyPermissions.CompaniesAsync`), since a reading request's unit of work is limited by the read permission. The
  screen offers Add files, Delete and drop only when it is true, and says why when the permission is held but the record
  may not be changed (English and Arabic).

No database-level company check is added for `attachments.files` (the row has no company column; adding one would need a
migration and a backfill from seven kinds of record). The endpoints are the only writers of file rows (the source gates
already confine the store and the rows to the module), and the new gates attack every write.

## Gates

- `AttachmentsWriteSetTests` (G2, partial, same environment, no new fixture): a company-limited holder (role in X only,
  working in X, access to Y) is refused upload and delete on Y's company record, branch and sequence with
  `permissionNotHeldInCompany`, the administrator's file stays, nothing is written, and the list says `canChange=false`;
  X's records accept both (control); working in Y the endpoint refuses outright. A branch-limited holder is refused on
  the company record and its sequence (`companyNeedsEveryBranch`) and on another branch, and is accepted on their own
  branch and on company Y. A one-company holder is refused on a currency (`workspaceNeedsEveryCompany`) and on a user
  who works in company Y only (`identity.userWorksBeyondOwnCompanies`), and accepted on a user of company X.
  Ratchet minimums `g2.attachmentCompanyScopeChecks` 24, `g2.attachmentBranchScopeChecks` 22,
  `g2.attachmentWorkspaceScopeChecks` 11.
- `AttachmentGateTests.Every_kind_of_record_that_belongs_to_a_company_or_the_whole_workspace_checks_the_records_write_rules_before_a_file_write`:
  a kind whose table has `company_id` must carry `WriteRefusal`, and any other kind without one must be reviewed in the
  test's list with its reason (contacts).
- Plants, run on this branch: (1) the upload check removed: the three new G2 tests fail (201 where 403 was expected on
  every refused case); (2) the delete check removed: the three fail (204); (3) `WriteRefusal` dropped for branches and
  currencies: the rule gate fails naming both.

## Other round-4 findings closed here

- The record heading's last-change line took its verb from a file's row ("Deleted by" a user after one of their files was
  deleted). The audit history's events now carry their table (`AuditEvent.Table`, additive), and the heading tells the
  record's own latest change (it reads 20 events instead of 6 so a run of file changes does not hide it). The history
  panel still lists file changes, marked as files.
- TIFF scans and HEIC/HEIF phone photos are accepted, checked by their signatures (TIFF byte order marks, the ISO base
  media `ftyp` box with a HEIF brand; MP4 and QuickTime are refused) and served as downloads.
- The sticky record header let fields scrolled under it show through the record pane's padding above it (labels over the
  title). The header paints the surface over that band (`box-shadow` of `--card-pad` upwards; in place the band is the
  card's own padding).

## Processor time

The gate adds three tests to an existing environment (about 4 s of wall time together on this machine, no new fixture or
database). The rule gate reads one catalog query. Each file write reads its record once more (one indexed lookup by id).
