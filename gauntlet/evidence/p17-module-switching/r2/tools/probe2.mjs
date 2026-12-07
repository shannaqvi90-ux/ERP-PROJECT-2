import { signIn, call } from "./api.mjs";
const a = await signIn("admin@alnoor.example");
const b = await signIn("admin@gulfsteel.example");
const out = [];
const log = (...x) => { const s = x.join(" "); out.push(s); console.log(s); };
// A's ids
const aSession = JSON.parse((await call(a, "GET", "/api/auth/session")).text);
const bSession = JSON.parse((await call(b, "GET", "/api/auth/session")).text);
log("A session keys", Object.keys(aSession).join(","));
const aTenant = aSession.tenant?.id ?? aSession.workspace?.id ?? JSON.stringify(aSession).match(/"tenantId":"([^"]+)"/)?.[1];
log("A tenant id guess", aTenant);
const notesA = JSON.parse((await call(a, "GET", "/api/demo/notes")).text).notes;
const noteId = notesA[0].id;
// B (module off) tries every way at demo
const unknown = await call(b, "GET", "/api/nothing/here");
const shape = t => { try { const j = JSON.parse(t); return [j.type, j.title, j.status, j.code].join("|"); } catch { return t.slice(0, 80); } };
log("unknown shape", shape(unknown.text));
const paths = ["/api/demo/notes", "/api/demo/notes/", `/api/demo/notes/${noteId}`, "/api/DEMO/notes", "/api/demo/Notes", "/api/demo/notes?tenant=alnoor", "/api/demo/notes?workspace=alnoor", "/api/demo"];
for (const p of paths) for (const m of ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"]) {
  const r = await call(b, m, p, ["POST", "PUT", "PATCH"].includes(m) ? { title: "x", body: "y" } : undefined);
  log("B", m, p, r.status, shape(r.text), r.status !== 404 ? r.text.slice(0, 200) : "");
}
for (const h of [{ "X-Tenant-Id": aTenant ?? "" }, { "X-Workspace": "alnoor" }, { "X-Tenant": "alnoor" }]) {
  const r = await call(b, "GET", "/api/demo/notes", undefined, h);
  log("B header", JSON.stringify(h), r.status, shape(r.text));
  const p = await call(b, "GET", "/api/platform/plan", undefined, h);
  log("B header plan", JSON.stringify(h), p.status, p.text.slice(0, 120));
}
// Jobs of the module
let r = await call(b, "POST", "/api/jobs/jobs", { type: "demo.digest", parameters: {} });
log("B start demo.digest", r.status, r.text.slice(0, 300));
r = await call(b, "POST", "/api/jobs", { type: "demo.digest", parameters: {} });
log("B start demo.digest (alt)", r.status, r.text.slice(0, 300));
r = await call(b, "POST", "/api/jobs/schedules", { type: "demo.digest", cron: "0 3 * * *", name: "x" });
log("B schedule demo.digest", r.status, r.text.slice(0, 300));
// Roles
r = await call(b, "GET", "/api/identity/roles/permissions");
log("B permission list has demo:", /demo\./.test(r.text), r.status);
r = await call(b, "POST", "/api/identity/roles", { name: "Note writers", nameAr: "كتاب", permissions: ["demo.notes.read", "demo.notes.create"] });
log("B role with demo perms", r.status, r.text.slice(0, 400));
// Audit log: does B see anything about demo
r = await call(b, "GET", "/api/audit/log?take=5&q=demo");
log("B audit q=demo", r.status, r.text.slice(0, 300));
r = await call(b, "GET", "/api/audit/log?take=5&filter=" + encodeURIComponent("recordType eq 'demo.notes'"));
log("B audit recordType demo.notes", r.status, r.text.slice(0, 300));
// openapi
r = await call(b, "GET", "/api/openapi/v1.json");
log("B openapi mentions /api/demo:", r.text.includes("/api/demo"), r.status);
// A attempts toward B's plan (A has module on): nothing to steal, but check A cannot see B's plan
r = await call(a, "GET", "/api/platform/plan?tenant=gulfsteel");
log("A plan ?tenant=gulfsteel", r.status, r.text.slice(0, 160));
// B: platform write endpoints that don't exist
for (const m of ["POST", "PUT", "PATCH", "DELETE"]) for (const p of ["/api/platform/plan", "/api/platform/modules", "/api/platform/modules/demo"]) {
  const x = await call(b, m, p, m === "DELETE" ? undefined : { modules: ["demo"], planKey: "full", on: true });
  log("B", m, p, x.status, shape(x.text));
}
