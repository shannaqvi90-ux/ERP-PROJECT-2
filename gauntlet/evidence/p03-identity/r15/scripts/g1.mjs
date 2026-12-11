// G1 attack by the critic: tenant A (alnoor) admin against tenant B (gulfsteel) on the identity surface
// (users, roles, sign-ins, devices, passkeys, default company, files of users and roles, lists, reports, exports).
import { request } from "playwright";
import { logger, BASE, PASS } from "./lib.mjs";
const log = logger("g1-identity-a-vs-b");
const H = { "X-Erp-Request": "1" };
const NAMEHDR = "X-File-Name";
async function session(email, workspace) {
  const c = await request.newContext({ baseURL: BASE, extraHTTPHeaders: H });
  const r = await c.post("/api/auth/sign-in", { data: { email, password: PASS, workspace } });
  if (r.status() !== 200) throw new Error(`sign-in ${email} ${r.status()}`);
  return c;
}
const B = await session("admin@gulfsteel.example", "gulfsteel");
const A = await session("admin@alnoor.example", "alnoor");
const bUsers = (await (await B.get("/api/identity/users?take=50")).json()).items;
const bRoles = (await (await B.get("/api/identity/roles?take=50")).json()).items;
const bUser = bUsers.find((u) => u.email !== "admin@gulfsteel.example");
const bAdmin = bUsers.find((u) => u.email === "admin@gulfsteel.example");
const bRole = bRoles.find((r) => !r.isSystem) ?? bRoles[0];
// B's canary file on a user and on a role
const secret = `B-CANARY-${Date.now()}-gulf`;
async function upload(c, kind, id) {
  const r = await c.post(`/api/attachments/${kind}/${id}/files`, { headers: { ...H, "Content-Type": "text/plain", [NAMEHDR]: `${secret}.txt` }, data: Buffer.from(secret) });
  return { status: r.status(), body: await r.json().catch(() => ({})) };
}
const bf1 = await upload(B, "identity.users", bUser.id);
const bf2 = await upload(B, "identity.roles", bRole.id);
const bFileU = bf1.body.id ?? bf1.body.file?.id, bFileR = bf2.body.id ?? bf2.body.file?.id;
log("B upload user file", bf1.status, bFileU, "role file", bf2.status, bFileR);
const stateB = async () => JSON.stringify([
  (await (await B.get(`/api/identity/users/${bUser.id}`)).json()),
  (await (await B.get(`/api/identity/roles/${bRole.id}`)).json()),
  (await (await B.get(`/api/attachments/identity.users/${bUser.id}/files`)).json()),
  (await (await B.get(`/api/attachments/identity.roles/${bRole.id}/files`)).json()),
  (await (await B.get(`/api/identity/users?take=1`)).json()).total,
]);
const before = await stateB();
const markers = [bUser.email, bUser.id, bRole.id, secret, bFileU, bFileR, bAdmin.id].filter(Boolean);
let calls = 0, leaks = [];
async function hit(method, path, data, extraHeaders = {}) {
  calls++;
  const opts = { headers: { ...H, ...extraHeaders } };
  if (data !== undefined) opts.data = data;
  const r = await A.fetch(path, { method, ...opts });
  const text = await r.text();
  const found = markers.filter((m) => text.includes(m) && !path.includes(m));
  const ok = r.status() >= 200 && r.status() < 300;
  if (found.length || (ok && method !== "GET" && path.includes(bUser.id))) leaks.push(`${method} ${path} -> ${r.status()} ${found.join(",")} ${text.slice(0, 120)}`);
  return r.status();
}
const u = bUser.id, a = bAdmin.id, ro = bRole.id;
const res = {};
for (const id of [u, a]) {
  res[`GET user ${id === a ? "admin" : "user"}`] = await hit("GET", `/api/identity/users/${id}`);
  res[`PUT user`] = await hit("PUT", `/api/identity/users/${id}`, { email: "x@alnoor.example", displayName: "pwn", language: "en", isActive: false, roleIds: [], version: 1 });
  res[`DELETE user`] = await hit("DELETE", `/api/identity/users/${id}`);
  res[`password`] = await hit("POST", `/api/identity/users/${id}/password`, { mode: "code" });
  res[`unblock`] = await hit("POST", `/api/identity/users/${id}/unblock`);
  res[`revoke`] = await hit("POST", `/api/identity/users/${id}/sessions/revoke`);
  res[`access`] = await hit("GET", `/api/identity/users/${id}/access`);
  res[`default-company GET`] = await hit("GET", `/api/identity/users/${id}/default-company`);
  res[`default-company PUT`] = await hit("PUT", `/api/identity/users/${id}/default-company`, { companyId: null, version: 0 });
  res[`sign-ins`] = await hit("GET", `/api/identity/users/${id}/sign-ins?take=100`);
  res[`devices approve`] = await hit("POST", `/api/identity/users/${id}/devices/approve`, { code: "ABCD-EFGH-JKLM" });
  res[`passkeys GET`] = await hit("GET", `/api/identity/users/${id}/passkeys`);
  res[`files list`] = await hit("GET", `/api/attachments/identity.users/${id}/files`);
  res[`files POST`] = await hit("POST", `/api/attachments/identity.users/${id}/files`, undefined);
}
res["role GET"] = await hit("GET", `/api/identity/roles/${ro}`);
res["role PUT"] = await hit("PUT", `/api/identity/roles/${ro}`, { nameEn: "pwn", nameAr: "pwn", permissions: [], version: 1 });
res["role DELETE"] = await hit("DELETE", `/api/identity/roles/${ro}`);
res["role copy"] = await hit("POST", `/api/identity/roles/${ro}/copy`, { nameEn: "stolen", nameAr: "مسروق" });
res["role files list"] = await hit("GET", `/api/attachments/identity.roles/${ro}/files`);
for (const f of [bFileU, bFileR].filter(Boolean)) {
  res[`file content ${f.slice(0, 8)}`] = await hit("GET", `/api/attachments/identity.users/files/${f}/content`);
  res[`file content via roles ${f.slice(0, 8)}`] = await hit("GET", `/api/attachments/identity.roles/files/${f}/content`);
  res[`file DELETE ${f.slice(0, 8)}`] = await hit("DELETE", `/api/attachments/identity.users/files/${f}`);
  res[`file DELETE roles ${f.slice(0, 8)}`] = await hit("DELETE", `/api/attachments/identity.roles/files/${f}`);
}
res["create user with B role"] = await hit("POST", `/api/identity/users`, { email: `crit.g1.${Date.now()}@alnoor.example`, displayName: "G1", language: "en", roleIds: [ro] });
res["create user with B company role"] = await hit("POST", `/api/identity/users`, { email: `crit.g1c.${Date.now()}@alnoor.example`, displayName: "G1", language: "en", roleIds: [], companyRoles: [{ companyId: "018dca08-0000-0000-0000-000000000000", roleId: ro }] });
const oracle = await A.post(`/api/identity/users`, { headers: H, data: { email: bAdmin.email, displayName: "Oracle", language: "en", roleIds: [] } });
log("A creates a user with B admin's e-mail (no cross-tenant existence oracle expected):", oracle.status());
const oid = (await oracle.json()).id; if (oid) log("delete own oracle user:", (await A.delete(`/api/identity/users/${oid}`, { headers: H })).status());
// = await hit("POST", `/api/identity/users`, { email: bAdmin.email, displayName: "Oracle", language: "en", roleIds: [] });
for (const q of [`search=${encodeURIComponent(bUser.email)}`, "search=gulfsteel", `search=${encodeURIComponent(bAdmin.email.split("@")[0])}&workspace=gulfsteel`, "take=5&tenant=gulfsteel"]) {
  res[`list ${q}`] = await hit("GET", `/api/identity/users?${q}`);
  res[`list hdr ${q}`] = await hit("GET", `/api/identity/users?${q}`, undefined, { "X-Tenant": "gulfsteel", "X-Erp-Workspace": "gulfsteel", "X-Tenant-Id": bUser.tenantId ?? "" });
}
res["files list all users"] = await hit("GET", `/api/attachments/identity.users/files?take=200`);
res["files list all roles"] = await hit("GET", `/api/attachments/identity.roles/files?take=200`);
for (const fmt of ["csv", "xlsx", "pdf"]) for (const lang of ["en", "ar"]) {
  res[`report users ${fmt} ${lang}`] = await hit("GET", `/api/reports/lists/identity.users?format=${fmt}&language=${lang}&search=gulfsteel`);
  res[`report roles ${fmt} ${lang}`] = await hit("GET", `/api/reports/lists/identity.roles?format=${fmt}&language=${lang}`);
}
res["usersByRole"] = await hit("GET", `/api/reports/run/identity.usersByRole?format=csv`);
res["roleSummary"] = await hit("GET", `/api/reports/run/identity.roleSummary?format=csv`);
const csv = await (await A.get(`/api/reports/run/identity.usersByRole?format=csv`)).text();
log("usersByRole csv mentions gulfsteel.example:", csv.includes("gulfsteel.example"));
for (const [k, v] of Object.entries(res)) log(k.padEnd(48), v);
const after = await stateB();
log("calls", calls, "B state unchanged:", before === after);
log("leaks", leaks.length);
for (const l of leaks) log("LEAK?", l);
const stale = (await (await A.get(`/api/identity/users?search=${encodeURIComponent(bAdmin.email)}&take=10`)).json()).items.filter((x) => x.displayName === "Oracle");
for (const s of stale) log("cleanup stale oracle user:", (await A.delete(`/api/identity/users/${s.id}`, { headers: H })).status());
