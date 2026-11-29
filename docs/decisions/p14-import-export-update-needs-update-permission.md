# p14: an import that updates records needs the update permission

Date: 2026-11-29 (round 5). Closes the round 4 critic's biggest gap (G2).

## Decision

- `ImportRecordType` has a required `UpdatePermission`, different from `Permission` (the create permission). `ModuleBuilder.ImportRecord` refuses a kind without one at start-up.
- `POST .../imports/{id}/run` with `onDuplicate=update` answers 403 unless the caller holds the kind's update permission. A check (`dryRun=true`) writes nothing and stays open to the create permission.
- The run itself also refuses: `ImportRunner.RunAsync` takes `updateAllowed`; the inline path passes the endpoint's answer and the background job carries `updateAllowed` in its payload, so a session that asks for update without it fails with `importUpdateDenied` before any row is read.
- `GET .../fields` answers `canUpdate`; the screen leaves the update choice out when it is false (English and Arabic text for the refusal in the module's resources).
- Gate: `ImportExportWriteSetTests.An_import_that_updates_records_already_there_needs_the_update_permission_too...` classifies every `ImportOnDuplicate` mode with the permission that guards it (a new mode fails the gate until classified), requires every registered kind to name an update permission, and runs update mode as a create-only user (403, no contacts write in the audit trail, city unchanged) and as a create+update user (200).

## Reason

The run endpoint declares only the create permission; the generic G2 gate sees only that. A mode that rewrites existing records is a different action and needs its own permission.

## Not done: attack on a downloaded tenant B export in ImportExportIsolationProbe

Tried: the victim (tenant B) downloads its finished export inside the probe before the attack. G1ImportExportAttackTests then failed with "Tenant B rows changed during the attack in: audit.entries, importexport.tenant_exports": the shared gate watches B's rows for any change, a download included. Changing that watch is p00's machinery, so the probe was reverted to read-only. The case is covered at module level instead: `TenantExportTests.After_one_workspace_downloaded_its_finished_export_another_workspace_gets_none_of_it_by_its_id` (B downloads, A attacks the id with and without switch headers). Needs from p00: a victim warm-up that runs before the gate takes its snapshot.

## Cost

No new data or jobs; one extra small gate test (about 10 s). Negligible processor time.
