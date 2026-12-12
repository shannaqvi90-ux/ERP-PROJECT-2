import { Client } from "./lib.mjs";
const tag = Date.now().toString(36);
const admin = new Client("admin");
await admin.signIn("admin@alnoor.example");
const viewer = new Client("viewer");
await viewer.signIn("viewer@alnoor.example");
const noaccess = new Client("noaccess");
await noaccess.signIn("noaccess@alnoor.example");

const roles = (await admin.req("GET", "/api/identity/roles?take=50")).json.items;
const adminRole = roles.find((r) => r.nameEn === "Administrator");
const staffRole = roles.find((r) => r.nameEn === "Staff");
console.log("admin role perms count:", adminRole?.permissions?.length, "staff perms count:", staffRole?.permissions?.length);

// 1. Read-only user cannot create users or roles, cannot write.
const checks = [];
const rc = await viewer.req("POST", "/api/identity/users", { email: `v${tag}@alnoor.example`, displayName: "x", language: "en", roleIds: [] });
checks.push(["viewer POST /users", rc.status, rc.json?.code]);
const rr = await viewer.req("POST", "/api/identity/roles", { nameEn: "x", nameAr: "x", permissions: [] });
checks.push(["viewer POST /roles", rr.status, rr.json?.code]);
const vu = (await viewer.req("GET", "/api/identity/users?take=1")).status;
checks.push(["viewer GET /users (has read)", vu]);

// 2. No-access user sees nothing.
const nu = await noaccess.req("GET", "/api/identity/users?take=1");
checks.push(["noaccess GET /users", nu.status, nu.json?.code]);
const nr = await noaccess.req("GET", "/api/identity/roles?take=1");
checks.push(["noaccess GET /roles", nr.status, nr.json?.code]);

// 3. Escalation: viewer (who lacks users.create) obviously blocked above. Now a privileged-but-limited
// actor: create a role that grants a permission the CALLER does not hold. Use a 'Staff'-limited admin?
// We only have full admin here; test that admin creating a user with a role is fine, but that the
// *grant-beyond-own* rule exists: sign in as a user whose role lacks identity.roles.create and have
// them try to copy Administrator.
// Build a limited operator: admin makes a role with only identity.users.read + identity.roles.read + identity.roles.create,
// assigns it to a fresh user, signs in as them, and tries to create a role granting a permission they lack.
const limitedPerms = ["identity.users.read", "identity.roles.read", "identity.roles.create", "identity.users.create"];
const mk = await admin.req("POST", "/api/identity/roles", { nameEn: "Limited " + tag, nameAr: "محدود " + tag, permissions: limitedPerms });
console.log("create limited role:", mk.status, mk.json?.code ?? "");
const limitedRoleId = mk.json?.id;
const opEmail = `limited.op.${tag}@alnoor.example`;
const mku = await admin.req("POST", "/api/identity/users", { email: opEmail, displayName: "Limited Op", language: "en", password: "Limited-Pass-2026!", roleIds: [limitedRoleId], mustChangePassword: false });
console.log("create limited op user:", mku.status, mku.json?.code ?? "");
const op = new Client("op");
console.log("limited op signs in:", (await op.signIn(opEmail, "Limited-Pass-2026!")).status);
// Op tries to create a role granting a permission it does NOT hold (e.g. identity.users.delete).
const esc1 = await op.req("POST", "/api/identity/roles", { nameEn: "Escalate " + tag, nameAr: "x", permissions: ["identity.users.delete", "contacts.contacts.delete"] });
checks.push(["ESC op creates role granting perms it lacks", esc1.status, esc1.json?.code]);
// Op tries to create a user whose role is Administrator (granting far more than op holds).
const esc2 = await op.req("POST", "/api/identity/users", { email: `pwn.${tag}@alnoor.example`, displayName: "Pwn", language: "en", roleIds: [adminRole.id] });
checks.push(["ESC op creates user with Administrator role", esc2.status, esc2.json?.code]);
// Op grants itself more: try to edit its own user to add the admin role (self-escalation). Find own id.
const self = (await op.req("GET", "/api/identity/users?search=" + encodeURIComponent(opEmail))).json.items.find((u) => u.email === opEmail);
let esc3 = { status: "n/a" };
if (self) {
  esc3 = await op.req("PUT", `/api/identity/users/${self.id}`, { displayName: "Limited Op", language: "en", isActive: true, roleIds: [limitedRoleId, adminRole.id], version: self.version });
}
checks.push(["ESC op adds Administrator role to itself", esc3.status, esc3.json?.code]);
// Op copies Administrator (grants more than held).
const esc4 = await op.req("POST", `/api/identity/roles/${adminRole.id}/copy`, { nameEn: "Copy Admin " + tag, nameAr: "x" });
checks.push(["ESC op copies Administrator role", esc4.status, esc4.json?.code]);

for (const c of checks) console.log(c.join("  "));
// cleanup
if (self) await admin.req("DELETE", `/api/identity/users/${self.id}`);
if (limitedRoleId) await admin.req("DELETE", `/api/identity/roles/${limitedRoleId}`);
