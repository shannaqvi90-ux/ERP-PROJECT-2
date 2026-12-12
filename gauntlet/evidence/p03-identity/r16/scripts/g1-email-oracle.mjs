// Cross-workspace e-mail existence oracle through tenant A's own sign-in history.
// Tenant A adds a user with a guessed address, makes one wrong sign-in naming its own workspace A,
// and reads its own user's sign-in history: a 'failed' row means no other workspace has the address;
// no row means some other workspace has a user with that e-mail.
import { Client } from "./lib.mjs";
const tag = Date.now().toString(36);
const A = new Client("A"); const B = new Client("B");
console.log("A admin", (await A.signIn("admin@alnoor.example")).status);
// Only to pick real addresses of B for the demonstration (A never uses B's session):
console.log("B admin (only to list a few real B addresses)", (await B.signIn("admin@gulfsteel.example")).status);
const bUsers = (await B.req("GET", "/api/identity/users?take=3")).json.items.map(u => u.email);
const guesses = [...bUsers, `nobody.${tag}@gulfsteel.example`, `ahmed.${tag}@gulfsteel.example`];
for (const email of guesses) {
  const c = await A.req("POST", "/api/identity/users", { email, displayName: "Probe " + tag, language: "en", roleIds: [] });
  const id = c.json?.id;
  const r = await new Client("X", "Probe/1").signIn(email, "Not-The-Password-" + tag, "alnoor");
  const h = (await A.req("GET", `/api/identity/users/${id}/sign-ins?take=10`)).json;
  const verdict = h.total === 0 ? "EXISTS in another workspace" : "exists in no other workspace";
  console.log(`${email.padEnd(44)} create ${c.status}  sign-in ${r.status}  A's history rows ${h.total}  => ${verdict}  (truth: ${bUsers.includes(email) ? "a B user" : "nobody"})`);
  await A.req("DELETE", `/api/identity/users/${id}`);
}
