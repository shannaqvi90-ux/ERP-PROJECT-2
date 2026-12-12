import { Client } from "./lib.mjs";
const A = new Client("A"); await A.signIn("admin@alnoor.example");
const btid = "0190a000-0000-7000-8000-000000000002";
const withHdr = (await A.req("GET", "/api/identity/users?take=200", undefined, { "X-Tenant-Id": btid })).json;
const plain = (await A.req("GET", "/api/identity/users?take=200")).json;
console.log("total with header:", withHdr.total, "total plain:", plain.total, "same total:", withHdr.total === plain.total);
const g = withHdr.items.filter(u => u.email.includes("gulfsteel.example")).map(u => u.email);
console.log("rows whose e-mail contains gulfsteel.example (A's own shadow invites):", g);
