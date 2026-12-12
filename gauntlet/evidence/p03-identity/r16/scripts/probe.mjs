import { Client } from "./lib.mjs";
const a = new Client("A"); console.log((await a.signIn("admin@alnoor.example")).status);
const r = await a.req("GET", "/api/identity/users?take=2"); console.log(r.status, JSON.stringify(r.json).slice(0, 600));
const ro = await a.req("GET", "/api/identity/roles?take=50"); console.log(ro.status, JSON.stringify(ro.json.items?.map(x=>[x.id,x.nameEn])).slice(0,1500));
