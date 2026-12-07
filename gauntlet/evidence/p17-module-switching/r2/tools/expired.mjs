import { signIn, call } from "./api.mjs";
const t = await signIn("owner@critic17.example", "Critic-Owner-2026!x");
const log = (...x) => console.log(x.join(" "));
let r = await call(t, "GET", "/api/platform/plan"); log("plan", r.status, r.text);
r = await call(t, "GET", "/api/identity/users?take=1"); log("read users", r.status);
r = await call(t, "GET", "/api/reports/lists/identity.users?format=csv&language=en"); log("list export csv (GET)", r.status, r.text.length);
r = await call(t, "POST", "/api/importexport/tenant-exports", { format: "csv" }); log("full export start (POST)", r.status, r.text.slice(0, 300));
r = await call(t, "GET", "/api/importexport/tenant-exports"); const items = JSON.parse(r.text).items ?? []; log("existing exports", items.length);
r = await call(t, "PUT", "/api/identity/me", { displayName: "x" }); log("a write", r.status, r.text.slice(0, 200));
