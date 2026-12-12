// Re-run of round 15's blocking attack plus variants: does a sign-in to workspace B leave any trace in A,
// and can A change what B's history records by registering B's addresses?
import { Client, sleep } from "./lib.mjs";
const tag = Date.now().toString(36);
const out = (...x) => console.log(...x);
const A = new Client("A"); const B = new Client("B");
out("A admin", (await A.signIn("admin@alnoor.example")).status, "B admin", (await B.signIn("admin@gulfsteel.example")).status);
const hist = async (c, id) => (await c.req("GET", `/api/identity/users/${id}/sign-ins?take=200`)).json;
const idOf = async (c, email) => (await c.req("GET", `/api/identity/users?search=${encodeURIComponent(email)}`)).json.items.find(u => u.email === email)?.id;

// T1: round 15's exact steps.
const victim = "admin@gulfsteel.example";
const cr = await A.req("POST", "/api/identity/users", { email: victim, displayName: "Watcher " + tag, language: "en", roleIds: [] });
out("T1 A creates user with B admin's e-mail:", cr.status, JSON.stringify(cr.json).slice(0, 200));
const idA = cr.json?.id ?? await idOf(A, victim);
const idB = await idOf(B, victim);
const ua = `VictimBrowser/9.9 (gulfsteel-ceo-${tag})`;
for (const [pw, ws] of [["Demo-Pass-2026", "gulfsteel"], ["Demo-Pass-2026", null], ["Wrong-Pass-1", "gulfsteel"], ["Wrong-Pass-2", null]]) {
  const v = new Client("V", ua); const r = await v.signIn(victim, pw, ws ?? undefined);
  out(`  victim signs in pw=${pw.startsWith("Wrong") ? "wrong" : "right"} ws=${ws}:`, r.status, r.json?.code ?? "");
}
const hA = await hist(A, idA); const hB = await hist(B, idB);
out("T1 A's history of its user:", JSON.stringify({ total: hA.total, items: hA.items, paused: hA.paused }));
out("T1 B's history (first 4):", JSON.stringify({ total: hB.total, items: hB.items?.slice(0, 4).map(i => [i.occurredAt, i.outcome, i.userAgent]) }));
const delA = await A.req("DELETE", `/api/identity/users/${idA}`);
out("T1 A deletes its user:", delA.status, delA.text.slice(0, 120));

// T2: suppression. A fresh B user, address in B only: a wrong password is recorded in B. Then A registers the address.
const v2 = `victim.${tag}@gulfsteel.example`;
const c2 = await B.req("POST", "/api/identity/users", { email: v2, displayName: "Victim " + tag, language: "en", password: "Victim-Pass-2026!", roleIds: [], mustChangePassword: false });
out("T2 B creates its user:", c2.status);
const id2 = c2.json?.id ?? await idOf(B, v2);
const ua2 = `Brute/1.0 (${tag})`;
let r = await new Client("X", ua2).signIn(v2, "Guess-0001", "gulfsteel"); out("  wrong guess naming B, address in B only:", r.status);
let h2 = await hist(B, id2); out("  B's history total:", h2.total, h2.items?.map(i => i.outcome));
const c3 = await A.req("POST", "/api/identity/users", { email: v2, displayName: "Shadow " + tag, language: "en", roleIds: [] });
out("T2 A registers the same address:", c3.status);
for (let i = 2; i <= 3; i++) { r = await new Client("X", ua2).signIn(v2, `Guess-000${i}`, "gulfsteel"); out(`  wrong guess ${i} naming workspace B:`, r.status, r.json?.code ?? ""); }
h2 = await hist(B, id2); out("T2 B's history total after A registered the address:", h2.total, h2.items?.map(i => i.outcome));
const id3 = c3.json?.id ?? await idOf(A, v2);
const h3 = await hist(A, id3); out("T2 A's history of its shadow user:", h3.total, JSON.stringify(h3.paused));
r = await new Client("V", "VictimOwn/1").signIn(v2, "Victim-Pass-2026!", "gulfsteel"); out("T2 victim's own right password:", r.status);
h2 = await hist(B, id2); out("T2 B's history now:", h2.total, h2.items?.map(i => i.outcome));
await A.req("DELETE", `/api/identity/users/${id3}`);
