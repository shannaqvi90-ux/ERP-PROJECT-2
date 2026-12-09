import { request } from "playwright";
const H = { "X-Erp-Request": "1" };
const A = await request.newContext({ baseURL: "http://localhost:20350", extraHTTPHeaders: H });
await A.post("/api/auth/sign-in", { data: { email: "admin@alnoor.example", password: "Demo-Pass-2026", workspace: "alnoor" } });
const it = (await (await A.get(`/api/identity/users?search=${encodeURIComponent("admin@gulfsteel.example")}&take=10`)).json()).items;
console.log(JSON.stringify(it.map(x => [x.id, x.displayName, x.email, x.tenantId])));
for (const x of it) { const r = await A.delete(`/api/identity/users/${x.id}`, { headers: H }); console.log(r.status(), (await r.text()).slice(0, 300)); }
