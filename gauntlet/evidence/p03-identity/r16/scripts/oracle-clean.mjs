import { Client } from "./lib.mjs";
const tag = Date.now().toString(36);
const A = new Client("A"); await A.signIn("admin@alnoor.example");
// Addresses: two that really exist in workspace gulfsteel (B), two that exist nowhere else.
const cases = [
  ["admin@gulfsteel.example", "a real B account"],
  ["viewer@gulfsteel.example", "a real B account"],
  [`ghost1.${tag}@gulfsteel.example`, "exists nowhere else"],
  [`ghost2.${tag}@anywhere.example`, "exists nowhere else"],
];
for (const [email, truth] of cases) {
  const c = await A.req("POST", "/api/identity/users", { email, displayName: "Oracle " + tag, language: "en", roleIds: [] });
  const id = c.json?.id;
  await new Client("X", "Oracle/1").signIn(email, "Definitely-Wrong-" + tag);  // no workspace named
  const h = (await A.req("GET", `/api/identity/users/${id}/sign-ins?take=10`)).json;
  const inferred = h.total === 0 ? "ELSEWHERE" : "nowhere else";
  const correct = (truth.startsWith("a real") ? "ELSEWHERE" : "nowhere else") === inferred;
  console.log(`${email.padEnd(40)} rows=${h.total}  inferred: ${inferred.padEnd(12)} truth: ${truth.padEnd(18)} ${correct ? "CORRECT" : "wrong"}`);
  await A.req("DELETE", `/api/identity/users/${id}`);
}
// clean up leftover shadow users from earlier scripts
const left = (await A.req("GET", "/api/identity/users?search=gulfsteel.example&take=50")).json.items.filter(u => u.email.includes("gulfsteel.example"));
for (const u of left) await A.req("DELETE", `/api/identity/users/${u.id}`);
console.log("cleaned leftover A shadow users:", left.length);
