import { signIn, call } from "./api.mjs";
const b = await signIn("admin@gulfsteel.example");
const log = (...x) => console.log(x.join(" "));
let r;
for (const type of ["demo.digest", "nosuch.kind"]) {
  r = await call(b, "POST", "/api/jobs/jobs", { type, parameters: {} });
  log("B start", type, r.status, r.text.replace(/"traceId":"[^"]+",?/, "").slice(0, 400));
  r = await call(b, "POST", "/api/jobs/schedules", { type, cron: "0 3 * * *", scheduleName: "x", name: "x", nameEn: "x", nameAr: "x" });
  log("B schedule", type, r.status, r.text.replace(/"traceId":"[^"]+",?/, "").slice(0, 400));
}
for (const perm of ["demo.notes.read", "nosuch.perm.read"]) {
  r = await call(b, "POST", "/api/identity/roles", { nameEn: "Note writers " + perm, nameAr: "كتاب " + perm, permissions: [perm] });
  log("B role with", perm, r.status, r.text.replace(/"traceId":"[^"]+",?/, "").slice(0, 400));
}
r = await call(b, "GET", "/api/audit/log?take=3&q=demo");
const j = JSON.parse(r.text); log("B audit q=demo total", j.total, JSON.stringify(j.items.map(i => [i.recordType ?? i.record?.type, i.recordLabel ?? i.record?.label, i.action])).slice(0, 400));
r = await call(b, "GET", "/api/audit/kinds");
log("B audit kinds", r.status, /demo/.test(r.text), r.text.slice(0, 200));
r = await call(b, "GET", "/api/importexport/tenant-exports");
log("B exports", r.status, r.text.slice(0, 200));
