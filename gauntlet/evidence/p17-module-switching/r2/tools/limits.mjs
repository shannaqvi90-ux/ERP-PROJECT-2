import { BASE, call } from "./api.mjs";
const log = (...x) => console.log(x.join(" "));
let r = await fetch(`${BASE}/api/auth/sign-in`, { method: "POST", headers: { "content-type": "application/json", "X-Erp-Request": "1" },
  body: JSON.stringify({ email: "owner@critic17.example", password: "Critic-Pass-2026x", newPassword: "Critic-Owner-2026!x", issueToken: true }) });
let j = await r.json(); log("first sign-in", r.status, j.code ?? "");
if (!j.token) { r = await fetch(`${BASE}/api/auth/sign-in`, { method: "POST", headers: { "content-type": "application/json", "X-Erp-Request": "1" }, body: JSON.stringify({ email: "owner@critic17.example", password: "Critic-Owner-2026!x", issueToken: true }) }); j = await r.json(); }
const t = j.token;
r = await call(t, "GET", "/api/platform/plan"); log("plan", r.status, r.text);
let created = 0, refused = null;
for (let i = 1; i <= 60; i++) {
  r = await call(t, "POST", "/api/identity/users", { email: `u${i}@critic17.example`, displayName: `User ${i}`, language: "en" });
  if (r.status === 201 || r.status === 200) { created++; continue; }
  refused = { i, status: r.status, text: r.text }; break;
}
log("created", created, "refused at", JSON.stringify(refused));
r = await call(t, "POST", "/api/identity/users", { email: `x1@critic17.example`, displayName: `X`, language: "ar" }, { "Accept-Language": "ar" });
log("refusal in Arabic", r.status, r.text);
r = await call(t, "GET", "/api/identity/users?take=1&filter=" + encodeURIComponent("email eq 'x1@critic17.example'")); log("x1 exists?", r.status, r.text.slice(0, 200));
r = await call(t, "GET", "/api/platform/plan"); log("plan after", r.status, r.text);
