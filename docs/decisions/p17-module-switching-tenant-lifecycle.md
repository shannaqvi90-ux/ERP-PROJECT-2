# p17: suspend, close and reactivate

Decision date: 2026-12-01. Piece p17 (needs-human #44).

## Decision

- `platform suspend|close|reactivate --code <tenant>` moves the plan row's state and, through the tenancy module's public
  contract (`ITenantLifecycle`), the workspace's own status, so the existing machinery stops every sign-in, every session
  and every job at once (the session resolver refuses a suspended workspace, the job runner skips it).
- `close` needs a retention period in days (`--retention-days`, else the setting `Erp:Platform:RetentionDays`). The product
  has no default: the period is a statutory question (UAE tax records and data protection law, CLAUDE.md rule 8) and is
  listed for the owner in needs-human. While it runs nothing is deleted, and a closing workspace can be reactivated.
- Operators find workspaces across tenants through the tenancy module's `IOperatorTenantDirectory` (database administrator
  connection, command line only); the platform module reads no tenancy table.

## Round 3 (2026-12-07)

- The older `./erp tenant activate --code <c>` (p02) no longer reopens a workspace the platform suspended or is closing: it reads
  the plan's state through the kernel's `ITenantPlanSource` and refuses, in English and Arabic, pointing to the one reopen rule
  (the console's Reactivate or `./erp platform reactivate`, which also ends the closing and its retention). Critic r2 reopened a
  closing workspace with it and wrote a contact and queued a job.
- Second layer: every authenticated API request of a workspace whose plan is not active answers 401 (`auth.required`), whatever
  the sign-in status says (the kernel's module-switch middleware asks the plan, which the session already reads), so a sign-in
  status changed behind the plan's back opens nothing. Signing out stays possible.
- Closing offers the full export through the operator console and the deletion after retention is built
  (`p17-module-switching-workspace-deletion.md`).
