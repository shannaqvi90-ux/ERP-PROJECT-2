# p17: plans, limits and the plan record

Decision date: 2026-12-01. Piece p17 (needs-human #44).

## Decision

- One row per tenant in `platform.tenant_plans` (tenant-owned, RLS forced, audited): the plan key, the
  switchable modules that are on (a `text[]`), `max_users`, `max_storage_bytes` (null: no limit), the state
  (`active`, `suspended`, `closing`), the retention date of a closing tenant and, when the plan comes from a
  licence file, the licence's id, holder, end date and grace days. A tenant with no row has no switchable module.
  The plan catalogue (`starter`, `standard`, `full`) is code, not a table: plans are product configuration, and
  prices are out of scope (billing needs a paid service, a human gate). `starter` has no business module
  and 50 users / 50 GB, `standard` every module with the same limits, `full` every module and no limit.
- Only operators change the row, with `./erp platform ...` (`Erp.Host platform ...`): `set-plan`, `module-on`,
  `module-off`, `suspend`, `reactivate`, `close`, `licence-apply`, `show`, `list`. Each runs as the application role
  bound to the tenant (RLS and the audit trail apply, the correlation id names the operator). A tenant's
  administrator only reads: `GET /api/platform/modules` and `GET /api/platform/plan` (screen "Plan and modules").
- Turning a module on needs the modules it `Requires` to be on; turning one off is refused while a module that is
  on needs it; core modules cannot be switched. Each refusal has a message in English and Arabic, printed
  by the command and used by the API. Every change is a change of the plan row in the audit trail.
- Limits are checked on the server before anything is written. The module that owns the thing counted implements
  `IPlanUsage` (identity: active users; attachments: bytes of files); the platform module sums them against the
  plan (`IPlanLimits`). Creating a user, turning an account or a whole list of accounts back on, and uploading a
  file ask first and answer 403 `plan.limit.users` / `plan.limit.storage` with the numbers, in the caller's language.
  A plan change below present use is refused (`limitBelowUse`).
- The same checks apply whether the plan was chosen by an operator or comes from a licence file: the licence sets the
  same row.

## Not built this round (recorded so the next round starts from here)

- The operator console as a web screen and API. It needs an operator identity separate from every tenant (its own
  sign-in, permission and audit), which is a design decision of its own; the command line does the same work meanwhile.
- The final deletion of a closed tenant's data after retention (database rows, files, search entries, with a record of
  the deletion that holds no tenant data). Closing stops sign-ins and jobs and keeps everything; the retention period is
  a statutory question and the owner's decision (needs-human).
- Offering the tenant's full export (p14) from the close screen: the export stays available to the closing tenant's
  administrators once reactivated; a closed tenant cannot sign in.
