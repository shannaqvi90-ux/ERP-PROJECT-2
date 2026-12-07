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

## Open

The deletion after retention is not built (see the plans-and-limits record).
