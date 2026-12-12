import { Client } from "./lib.mjs";
const A = new Client("A");
const B = new Client("B");
await A.signIn("admin@alnoor.example");
await B.signIn("admin@gulfsteel.example");
const bu = (await B.req("GET", "/api/identity/users?take=5")).json.items;
const br = (await B.req("GET", "/api/identity/roles?take=5")).json.items;
const bUser = bu.find((u) => u.email === "accountant@gulfsteel.example") ?? bu[1];
const bRole = br.find((r) => !r.isSystem) ?? br[0];
const bComp = (await B.req("GET", "/api/identity/companies")).json;
const bCompId = (bComp.items ?? bComp)[0]?.id;
const beforeU = (await B.req("GET", `/api/identity/users/${bUser.id}`)).text;
const beforeR = (await B.req("GET", `/api/identity/roles/${bRole.id}`)).text;
const btid = "0190a000-0000-7000-8000-000000000002";
const calls = [
  ["GET", `/api/identity/users/${bUser.id}`],
  ["PUT", `/api/identity/users/${bUser.id}`, { displayName: "pwn", version: bUser.version }],
  ["POST", `/api/identity/users/${bUser.id}/password`, { password: "Pwned-Pass-2026!" }],
  ["POST", `/api/identity/users/${bUser.id}/unblock`, {}],
  ["DELETE", `/api/identity/users/${bUser.id}`],
  ["POST", `/api/identity/users/${bUser.id}/sessions/revoke`, {}],
  ["GET", `/api/identity/users/${bUser.id}/access`],
  ["GET", `/api/identity/users/${bUser.id}/default-company`],
  ["PUT", `/api/identity/users/${bUser.id}/default-company`, { companyId: bCompId, version: bUser.version }],
  ["GET", `/api/identity/users/${bUser.id}/sign-ins`],
  ["POST", `/api/identity/users/${bUser.id}/devices/approve`, { code: "ABCD-EFGH" }],
  ["GET", `/api/identity/roles/${bRole.id}`],
  ["PUT", `/api/identity/roles/${bRole.id}`, { nameEn: "pwn", nameAr: "pwn", permissions: [], version: bRole.version }],
  ["POST", `/api/identity/roles/${bRole.id}/copy`, { nameEn: "stolen", nameAr: "stolen" }],
  ["DELETE", `/api/identity/roles/${bRole.id}`],
  ["POST", "/api/identity/users", { email: "x" + Date.now() + "@alnoor.example", displayName: "x", language: "en", roleIds: [bRole.id] }],
  ["POST", "/api/identity/users", { email: "y" + Date.now() + "@alnoor.example", displayName: "y", language: "en", roleIds: [], companyRoles: [{ roleId: bRole.id, companyId: bCompId }] }],
  ["GET", `/api/identity/users?search=${encodeURIComponent("accountant@gulfsteel")}`],
  ["GET", `/api/identity/users?search=${encodeURIComponent(bUser.displayName)}&take=50`],
  ["GET", "/api/identity/users", undefined, { "X-Tenant-Id": btid }],
];
for (const [m, p, b, h] of calls) {
  const r = await A.req(m, p, b, h);
  const txt = typeof r.text === "string" ? r.text : "";
  const leak = txt.includes("gulfsteel") || (r.status === 200 && m === "GET" && txt.includes(bUser.id));
  const label = p.replace(bUser.id, "<Buser>").replace(bRole.id, "<Brole>").slice(0, 70);
  console.log(m.padEnd(6), label.padEnd(72), r.status, leak ? "LEAK?" : "ok", r.status < 300 ? txt.slice(0, 90) : (r.json?.code ?? ""));
}
const afterU = (await B.req("GET", `/api/identity/users/${bUser.id}`)).text;
const afterR = (await B.req("GET", `/api/identity/roles/${bRole.id}`)).text;
console.log("B user unchanged:", beforeU === afterU, "B role unchanged:", beforeR === afterR);
const ch = new Client("ch");
console.log("B accountant still signs in:", (await ch.signIn("accountant@gulfsteel.example")).status);
