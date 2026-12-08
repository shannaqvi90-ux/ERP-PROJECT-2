// Self-test of the identity screens' permission gate (src/modules/identity/screens.test.tsx).
//
// Each plant offers on screen an action the user's permissions refuse. For every plant this
// script copies the web sources to a temporary folder, applies the plant there (never in the
// working tree), runs the gate, and requires the gate to FAIL on an assertion. A plant the gate
// does not catch fails this script. U1 is critic p03 round 2's plant (New role shown without
// identity.roles.create); the others are the same fault on the other actions of these screens.
//
// Usage: node scripts/identity-plant-self-test.mjs   (from web/, after npm ci)
import { spawnSync } from "node:child_process";
import { cpSync, mkdtempSync, readFileSync, rmSync, symlinkSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";

const web = resolve(import.meta.dirname, "..");
const gate = "src/modules/identity/screens.test.tsx";

/** The gate's block for the sign-in history's actions (critic p03 rounds 13 and 14). */
const history = "the sign-in history offers its server-guarded actions only to those the server lets do them";

/** Each edit replaces exactly one occurrence of `find` in `file`. */
const plants = [
  {
    id: "U-passkeys",
    what: "A user's passkeys offered for removal to someone who may not change users (critic p03 round 8's new levers)",
    edits: [{ file: "src/modules/identity/UserPanel.tsx", find: "          canRemove={allowed.signOutEverywhere}", replace: "          canRemove={!self}" }],
  },
  {
    id: "U1",
    what: "New role offered without identity.roles.create",
    // The screen offers New through the record panel, which is given the permission: the plant
    // shows the button regardless and makes it open a new role.
    edits: [
      { file: "src/modules/identity/RolesPage.tsx", find: "            panel.startNew && (", replace: "            (" },
      { file: "src/modules/identity/RolesPage.tsx", find: "onClick={panel.startNew}", replace: "onClick={() => panel.onOpenIdChange(newRecord)}" },
    ],
  },
  {
    id: "U1-users",
    what: "New user offered without identity.users.create",
    edits: [
      { file: "src/modules/identity/UsersPage.tsx", find: "            panel.startNew && (", replace: "            (" },
      { file: "src/modules/identity/UsersPage.tsx", find: "onClick={panel.startNew}", replace: "onClick={() => panel.onOpenIdChange(newRecord)}" },
    ],
  },
  {
    id: "U1-shortcut",
    what: "Alt+N opens a new role without identity.roles.create",
    edits: [
      { file: "src/modules/identity/RolesPage.tsx", find: "    enabled: Boolean(panel.startNew),", replace: "    enabled: true," },
      { file: "src/modules/identity/RolesPage.tsx", find: "    run: () => panel.startNew?.(),", replace: "    run: () => panel.onOpenIdChange(newRecord)," },
    ],
  },
  {
    id: "U-delete",
    what: "Delete role offered without identity.roles.delete (critic p03 round 1)",
    edits: [{ file: "src/modules/identity/model.ts", find: '    delete: !role.isSystem && !beyondOwn && held.has("identity.roles.delete"),', replace: "    delete: !role.isSystem && !beyondOwn," }],
  },
  {
    id: "U-copy",
    what: "Copy role offered for a role granting more than the user holds",
    edits: [{ file: "src/modules/identity/model.ts", find: '    copy: !beyondOwn && held.has("identity.roles.create"),', replace: '    copy: held.has("identity.roles.create"),' }],
  },
  {
    id: "U2",
    what: "A user's grants compared only on identity permissions (critic p03 round 3)",
    edits: [
      {
        file: "src/modules/identity/model.ts",
        find: "  const grantsBeyond = (id: string) => roles.find((r) => r.id === id)?.permissions.some((p) => !held.has(p)) ?? true;",
        replace: '  const grantsBeyond = (id: string) => roles.find((r) => r.id === id)?.permissions.some((p) => p.startsWith("identity.") && !held.has(p)) ?? true;',
      },
    ],
  },
  {
    id: "U-unreadable",
    what: "Roles the screen cannot read counted as within the signed-in user (critic p03 round 5: a clerk offered Save on the Administrator)",
    edits: [
      {
        file: "src/modules/identity/model.ts",
        find: "  const grantsBeyond = (id: string) => roles.find((r) => r.id === id)?.permissions.some((p) => !held.has(p)) ?? true;",
        replace: "  const grantsBeyond = (id: string) => roles.find((r) => r.id === id)?.permissions.some((p) => !held.has(p)) ?? false;",
      },
    ],
  },
  {
    id: "U2-roles",
    what: "A role's grants compared only on identity permissions",
    edits: [
      {
        file: "src/modules/identity/model.ts",
        find: "  const beyondOwn = role.permissions.some((p) => !everywhere.has(p));",
        replace: '  const beyondOwn = role.permissions.some((p) => p.startsWith("identity.") && !everywhere.has(p));',
      },
    ],
  },
  {
    id: "U-company-roles",
    what: "Roles held in one company left out of what a user holds",
    edits: [{ file: "src/modules/identity/model.ts", find: "    (user.companyRoles ?? []).some((c) => grantsBeyond(c.roleId)) ||\n", replace: "" }],
  },
  {
    id: "U-elsewhere",
    what: "A user holding roles in companies the signed-in user does not work in treated as editable",
    edits: [{ file: "src/modules/identity/model.ts", find: "    user.rolesElsewhere === true ||\n", replace: "" }],
  },
  {
    // Critic p03 round 7, plant Pf on screen: grants held through a role in the working company
    // taken as held in every company when judging a role.
    id: "U-workspace",
    what: "A role's grants judged against the session's permissions (the working company's included), not those held everywhere",
    edits: [{ file: "src/modules/identity/model.ts", find: "  const beyondOwn = role.permissions.some((p) => !everywhere.has(p));", replace: "  const beyondOwn = role.permissions.some((p) => !held.has(p));" }],
  },
  {
    // Critic p02 round 8 (routed): the server's refusal of an account read alone ignored on screen.
    id: "U-refused",
    what: "The server's refusal of acting on an account (it reaches companies the signed-in user does not work in) ignored",
    edits: [{ file: "src/modules/identity/model.ts", find: "    (!self && Boolean(user.refused));", replace: "    false;" }],
  },
  // Critic p03 rounds 13 and 14 (gate-backlog row 1): the sign-in history's own actions, offered to someone who may only read it.
  {
    id: "U-approve",
    block: history,
    what: "'Let a device sign in' (form and palette command) offered to anyone who can read the sign-in history (critic p03 rounds 13 and 14)",
    edits: [{ file: "src/modules/identity/UserPanel.tsx", find: "  const canApprove = canUnblock && (sharedPaused || !!history?.deviceApprovalUntil);", replace: "  const canApprove = sharedPaused || !!history?.deviceApprovalUntil;" }],
  },
  {
    id: "U-approve-form",
    block: history,
    what: "The device approval form shown without the right to change the user (its command still hidden)",
    edits: [{ file: "src/modules/identity/UserPanel.tsx", find: "      {canApprove && (", replace: "      {(sharedPaused || !!history?.deviceApprovalUntil) && (" }],
  },
  {
    id: "U-approve-command",
    block: history,
    what: "The palette command identity.users.approveDevice offered without the right to change the user (its form still hidden)",
    edits: [{ file: "src/modules/identity/UserPanel.tsx", find: "    enabled: canApprove,", replace: "    enabled: sharedPaused || !!history?.deviceApprovalUntil," }],
  },
  {
    id: "U-unblock",
    block: history,
    what: "Allow sign-in again shown to anyone who can read the sign-in history",
    edits: [{ file: "src/modules/identity/UserPanel.tsx", find: "          {canUnblock && (", replace: "          {history.paused.length > 0 && (" }],
  },
  {
    id: "U-unblock-command",
    block: history,
    what: "The palette command identity.users.unblock offered to anyone who can read the sign-in history",
    edits: [{ file: "src/modules/identity/UserPanel.tsx", find: "    enabled: canUnblock && (history?.paused.length ?? 0) > 0,", replace: "    enabled: (history?.paused.length ?? 0) > 0," }],
  },
  {
    id: "U-history-access",
    block: history,
    what: "The sign-in history's actions judged by the right to read it, not to change the user",
    edits: [{ file: "src/modules/identity/UserPanel.tsx", find: "canUnblock={allowed.unblock}", replace: 'canUnblock={can("identity.signIns.read")}' }],
  },
  {
    id: "U-unblock-beyond",
    block: history,
    what: "Unblocking and letting a device in offered on someone beyond the signed-in user, and without identity.users.update",
    edits: [{ file: "src/modules/identity/model.ts", find: '    unblock: others && held.has("identity.users.update"),', replace: "    unblock: !self," }],
  },
  {
    id: "U-reset-history",
    block: history,
    what: "Reset password offered from the sign-in history's palette without the right to reset",
    edits: [{ file: "src/modules/identity/UserPanel.tsx", find: "    enabled: elsewhere && allowed.resetPassword,", replace: "    enabled: elsewhere," }],
  },
  {
    id: "U-signout-history",
    block: history,
    what: "Sign out everywhere offered from the sign-in history's palette without the right to change the user",
    edits: [{ file: "src/modules/identity/UserPanel.tsx", find: "    enabled: elsewhere && allowed.signOutEverywhere,", replace: "    enabled: elsewhere," }],
  },
  {
    id: "U-delete-history",
    block: history,
    what: "Delete user offered from the sign-in history's palette for someone who signed in, or without the right to delete",
    edits: [{ file: "src/modules/identity/UserPanel.tsx", find: "    enabled: elsewhere && allowed.delete,", replace: "    enabled: elsewhere," }],
  },
  {
    id: "U-signout-beyond",
    block: history,
    what: "Sign out everywhere offered on someone beyond the signed-in user",
    edits: [{ file: "src/modules/identity/model.ts", find: '    signOutEverywhere: others && held.has("identity.users.update"),', replace: '    signOutEverywhere: !self && held.has("identity.users.update"),' }],
  },
  {
    id: "U-reset-beyond",
    block: history,
    what: "Reset password offered on someone beyond the signed-in user",
    edits: [{ file: "src/modules/identity/model.ts", find: '    resetPassword: others && held.has("identity.users.resetPassword"),', replace: '    resetPassword: !self && held.has("identity.users.resetPassword"),' }],
  },
  {
    id: "U-deactivate",
    block: history,
    what: "A user's details (Active among them) editable by someone who may only read users",
    edits: [{ file: "src/modules/identity/model.ts", find: '    edit: held.has("identity.users.update") && !beyondOwn,', replace: '    edit: held.has("identity.users.read") && !beyondOwn,' }],
  },
];

function copyWeb() {
  const dir = mkdtempSync(join(tmpdir(), "erp-web-identity-plant-"));
  for (const entry of ["src", "scripts", "index.html", "package.json", "tsconfig.json", "vite.config.ts"]) {
    cpSync(join(web, entry), join(dir, entry), { recursive: true });
  }
  symlinkSync(join(web, "node_modules"), join(dir, "node_modules"), "dir");
  return dir;
}

function apply(dir, edit, plant) {
  const path = join(dir, edit.file);
  const text = readFileSync(path, "utf8");
  const count = text.split(edit.find).length - 1;
  if (count !== 1) throw new Error(`plant ${plant.id}: '${edit.find.slice(0, 60)}…' occurs ${count} times in ${edit.file} (the plant no longer fits the code; update it)`);
  writeFileSync(path, text.replace(edit.find, edit.replace));
}

/** A planted run stops at the first failed test (--bail=1): one assertion failing catches the plant as
 * surely as all of them (the plant must still fail an assertion, see below), and the rest of the gate
 * is not run for nothing. The unplanted control runs the whole gate. */
function runGate(dir, planted = false, block = undefined) {
  return spawnSync(join(dir, "node_modules", ".bin", "vitest"), ["run", ...(planted ? ["--bail=1"] : []), ...(block ? ["-t", block] : []), gate], { cwd: dir, encoding: "utf8" });
}

// A plant may name the block of the gate written for its fault (`block`, a test-name pattern): the planted run then runs that
// block alone. A failing block fails the whole gate as surely (the gate is every block, and the unplanted control above runs all
// of them), and the run does not first sit through the rest of the file (the sign-in history block is the file's last).

const problems = [];
// The control: the unplanted copy passes the gate (else a failing gate would "catch" every plant).
{
  const dir = copyWeb();
  try {
    const control = runGate(dir);
    if (control.status !== 0) problems.push(`control: the gate fails without any plant:\n${control.stdout}\n${control.stderr}`);
    else console.log("control: the gate passes on the unplanted product");
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}
for (const plant of plants) {
  const dir = copyWeb();
  try {
    for (const edit of plant.edits) apply(dir, edit, plant);
    const result = runGate(dir, true, plant.block);
    const output = `${result.stdout}\n${result.stderr}`;
    if (result.status === 0) problems.push(`${plant.id} (${plant.what}): the gate PASSED with the plant in place`);
    // Caught by an assertion of the gate, not by a plant that no longer compiles or loads.
    else if (!/AssertionError/.test(output) || /SyntaxError|Transform failed|Failed to load/.test(output))
      problems.push(`${plant.id}: the gate failed for another reason than the planted fault:\n${output.slice(-3000)}`);
    else console.log(`${plant.id}: caught (${plant.what})`);
  } catch (error) {
    problems.push(String(error instanceof Error ? error.message : error));
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}
if (problems.length > 0) {
  console.error(`\nidentity screens permission gate self-test FAILED:\n  ${problems.join("\n  ")}`);
  process.exit(1);
}
console.log(`identity screens permission gate self-test: ${plants.length} plants, all caught`);
