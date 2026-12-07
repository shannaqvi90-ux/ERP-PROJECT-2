# p17: closing a workspace, its full export and its deletion after retention

Decision date: 2026-12-07. Piece p17, round 3 (needs-human #44, #45). Critic r2: closing never deleted anything, the full
export was not offered during retention, and `./erp tenant activate` silently reopened a closed workspace.

## Decision

- **Closing** (console or `./erp platform close`) stops every sign-in and job at once (as before) and starts the retention
  period. The period is a setting (`Erp:Platform:RetentionDays`, compose `ERP_RETENTION_DAYS`) or given with the close; the
  product has no default and refuses to close without one (`retentionNotSet`), because the period is a statutory question
  (UAE tax records and data protection law, CLAUDE.md rule 8; needs-human #45, open). During the period the workspace can be
  reactivated (one reopen rule: the console's Reactivate or `./erp platform reactivate`).
- **The full export during retention.** A closing workspace has no sign-in and runs no job, so it cannot take its own export.
  The operator console's "Download full export (CSV/JSON)" (manage permission, closing workspaces only, logged) writes the same
  zip as p14's export at once and hands it to the operator to pass to the customer. p14's export writer was split out of its
  job (`TenantExportJobHandler.WriteZipAsync`) and is reached through its public contract `ITenantExports.WriteAsync`; it reads
  in a unit of work bound to that one workspace (row-level security), writes nothing to the workspace, and keeps p14's size
  limit.
- **The deletion** (`./erp platform purge-due [--code <code>]`, the operator's command line): for each closing workspace whose
  retention period has ended (refused otherwise: `notClosing`, `retentionRunning`, nothing deleted), in one transaction with the
  administrator connection: every row of every table that carries the workspace's `tenant_id` (records, their audit trail,
  search entries, sessions, jobs, exports, files' records, the plan) and the workspace row itself; then its stored files through
  the attachments module's contract `IAttachmentPurge` (the folder named by the workspace's id). The administrator connection
  and `session_replication_role = replica` for that one transaction are needed because the audit trail and the other append-only
  tables refuse deletes to every other role by design; the transaction deletes only rows whose `tenant_id` is the one
  workspace. The console shows a workspace whose period has ended as "deletion due" with the command; the deletion itself
  stays with the command line, which already holds the administrator connection (the console never does).
- **The record of the deletion** (`platform.tenant_deletions`) holds no workspace data: when it was closed, kept until and
  deleted, how many tables, rows, files and bytes, which operator, and the SHA-256 of the workspace's id (so an operator who kept
  the id can show it was deleted). The operator log's lines about the workspace lose its id and point to the deletion record.

## Not done here

- The retention period itself (human gate, needs-human #45 item 7).
- Running the deletion on a timer: the operator runs `purge-due` (by hand or from the host's own scheduler, outside this
  repository); a timer inside the product would need the administrator connection in a long-running process.
- Copies of the data outside the database and the attachment volume (database backups, the export the operator downloaded) are
  the operator's: the deletion record is what they show it against.
