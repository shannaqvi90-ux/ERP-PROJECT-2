import { request } from "playwright";
const H = { "X-Erp-Request": "1" };
const A = await request.newContext({ baseURL: "http://localhost:20350", extraHTTPHeaders: H });
await A.post("/api/auth/sign-in", { data: { email: "admin@alnoor.example", password: "Demo-Pass-2026", workspace: "alnoor" } });
const h = await (await A.get(`/api/identity/users/01a25c5d-fddf-73e6-aca3-e6a978a3dc64/sign-ins?take=20`)).json();
console.log(JSON.stringify(h, null, 1).slice(0, 2500));
