# p10 round 10: sequences every company of a workspace shares

Date: 2026-12-07. Status: accepted.

## Why

Contacts belong to the whole workspace, not to one company (p16). p10's sequences were per company, so contacts
kept a counter of their own and the p16 r4 critic found two contacts with one reference. p10 now numbers records
every company shares with one sequence per workspace and document type, with the same pattern settings,
uniqueness and concurrency guarantees as a company's sequence. p16 registers its type next run; p10 does not touch
the contacts module.

## Contract (additive, backward compatible)

- `NumberScope.Company` (default) / `NumberScope.Workspace`; `NumberedDocumentType(..., Scope: NumberScope.Workspace)`.
  A workspace type has no branch (`{BRANCH}` and counting per branch are refused: `numberingWorkspaceNoBranch`), and a
  tax type is never workspace-wide (each registrant numbers its own, owner rule 6): both are definition problems.
- `NumberRequest.ForWorkspace(type, date, sourceId)` asks for a number with no company. A company given for a
  workspace type, a branch given for it, or no company for a company type is refused with
  `NumberingException.ScopeMismatch` (EN/AR `problem.numbering.scopeMismatch`), never silently ignored.
- `IssuedNumber` and `NumberPreview` gain `Scope` (default `company`, so existing callers compile unchanged).
- A module's own registration of a key replaces the platform's stand-in of the same key
  (`StandardDocumentTypes`). p10 registers a stand-in `contacts.contact` (`CT-`, 6 digits, never resets, gapless:
  the contacts module's current form), so the screen and the gates have the surface now; when p16 registers
  `contacts.contact` itself, its definition wins without editing p10. Two registrations by modules still fail at start.

## Storage: three tables of their own, not a nullable company

`numbering.workspace_sequences` (one per workspace and type; `IWorkspaceWide`), `numbering.workspace_counters` (one per
sequence and period) and `numbering.workspace_issued_numbers` (unique per workspace, type and number).

- Company tables carry `company_id NOT NULL` with the standard `company_scope` and `company_write_*` policies, which
  G1/G2 compare exactly; a nullable company or a widened policy would weaken the company gates. A workspace table is
  a plain tenant table (forced RLS, the standard `tenant_isolation` policy) as contacts are.
- `workspace_sequences` is `IWorkspaceWide`: the kernel refuses its write unless the unit of work holds the whole
  workspace (every company, every branch, and the permission workspace-wide), and the G1 company and branch attacks
  attack it with the other workspace-wide tables. The endpoint refuses first with 403
  `numbering.workspaceNeedsEveryCompany` (EN/AR). `canUpdate` follows the same test.
- Counters and numbers given are written by any user who saves a record of the kind, whichever company they work
  in: tenant data, not company data. Numbers given are inserts only: UPDATE and DELETE are revoked from `erp_app`
  (owner rule 2 kept for them too; `WorkspaceSequenceTests` checks the database refuses both).
- Takes reuse the company statements' shape: one `INSERT … ON CONFLICT DO UPDATE` that locks the counter row in the
  caller's transaction (gapless; a rolled-back record gives its number back) or in a short transaction of its own
  bound to the caller's tenant and actor (standard), then the register insert, refused on a repeated number.
- Audit: all three tables carry the standard capture trigger (name columns left out); the counter is named by the
  database from its sequence (`numbering.name_workspace_counter`), a number given by itself; all three are
  registered audited records and are in the tenant export.

## Screen and API

Same list, record and PUT (`/api/numbering/sequences[/{id}]`): rows gain `scope`; a workspace row has `companyId`
null and shows "All companies" / "كل الشركات" in the company column. The form hides the per-branch switch and the
`{BRANCH}` token hint, says why in a note, names History by `numbering.workspace_sequences`, and is read-only with
the reason for anyone who does not hold the whole workspace. The endpoint permission map is unchanged (same routes).
A pattern change that could give a number already given is refused for workspace sequences of every type (a
workspace's records are found by their reference).

## Gates

- G1: `G1NumberingContractTests` now fingerprints tenant B's workspace tables as well, asks every workspace type
  naming tenant B's companies or branches (refused, `ScopeMismatch`), asks each company type as a workspace one
  (refused), and asks rightly as a job and as users limited to one company or with the permission in one company:
  the number must come from tenant A's own sequence (prefixes that tell the two apart in the gate seed). Attack
  count 220 -> 264 (ratchet raised). The HTTP, list, database and company gates reach the new tables and rows
  generically (list rows, record ids, tenant tables, `IWorkspaceWide` tables).
- G2: `NumberingWriteSetTests` sends every documented change to the shared sequence as a user holding exactly
  `numbering.sequences.update` and judges its writes (that sequence's pattern columns, its own counters'
  next_value), and refuses a reader and a caller who does not hold the whole workspace with nothing written.
- Rule 4: `NumberingAuditGateTests` finds the module's audited tables in the database (six at least) and requires
  labels for the workspace tables' choices.

## Not done here

- Attachments on a shared sequence (the attachments record type stays `numbering.sequences`, company sequences only).
- The demo seeds no numbers on the shared contact sequence: contacts are still numbered by the contacts module until
  p16 switches over, and fake register rows would disagree with the contacts list.

Processor time added: one test class (6 tests, about 30 s on a quiet machine), 44 more contract attacks
(each a short unit of work), two G2 tests (about 20 requests). Expect well under 200 s per verify.
