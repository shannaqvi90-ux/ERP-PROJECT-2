import { signIn, call } from "./api.mjs";
const log = (...x) => console.log(x.join(" "));
const t = await signIn("owner@critic17.example", "Critic-Owner-2026!x");
let r = await call(t, "GET", "/api/identity/users?take=5&q=" + encodeURIComponent("u4"));
const ids = JSON.parse(r.text).items.filter(u => /^u4\d?@/.test(u.email)).slice(0, 1).map(u => u.id);
for (const id of ids) { r = await call(t, "DELETE", `/api/identity/users/${id}`); log("delete", id, r.status); }
r = await call(t, "GET", "/api/platform/plan"); log("before race", JSON.stringify(JSON.parse(r.text).limits));
const results = await Promise.all(Array.from({ length: 12 }, (_, i) => call(t, "POST", "/api/identity/users", { email: `race${i}@critic17.example`, displayName: `Race ${i}`, language: "en" })));
log("race statuses", results.map(x => x.status).join(","));
r = await call(t, "GET", "/api/platform/plan"); log("after race", JSON.stringify(JSON.parse(r.text).limits));
