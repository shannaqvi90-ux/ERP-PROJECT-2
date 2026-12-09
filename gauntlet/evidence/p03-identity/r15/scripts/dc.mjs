import { request } from "playwright";
const c = await request.newContext({ baseURL: "http://localhost:20350", extraHTTPHeaders: { "X-Erp-Request": "1" } });
console.log((await c.post("/api/auth/sign-in", { data: { email: "admin@alnoor.example", password: "Demo-Pass-2026", workspace: "alnoor" } })).status());
const us = await (await c.get("/api/identity/users?search=crit.lock&take=5")).json();
const id = us.items[0].id;
const dc = await (await c.get(`/api/identity/users/${id}/default-company`)).json();
console.log(JSON.stringify(dc));
const comps = await (await c.get(`/api/identity/companies`)).json();
console.log(JSON.stringify(comps).slice(0, 400));
const list = comps.items ?? comps;
for (const co of list) { const r = await c.put(`/api/identity/users/${id}/default-company`, { data: { companyId: co.id, version: (await (await c.get(`/api/identity/users/${id}/default-company`)).json()).version } }); console.log(co.code ?? co.id, r.status(), (await r.text()).slice(0, 200)); }
