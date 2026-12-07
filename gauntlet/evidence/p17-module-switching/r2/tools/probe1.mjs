import { signIn, call } from "./api.mjs";
const a = await signIn("admin@alnoor.example");
const b = await signIn("admin@gulfsteel.example");
for (const [who, t] of [["A", a], ["B", b]]) {
  for (const p of ["/api/platform/modules", "/api/platform/plan", "/api/demo/notes", "/api/nothing/here", "/api/jobs/types"]) {
    const r = await call(t, "GET", p);
    console.log(who, "GET", p, r.status, r.text.slice(0, 600));
  }
  const s = await call(t, "GET", "/api/auth/session");
  const j = JSON.parse(s.text);
  console.log(who, "session menu", JSON.stringify(j.menu?.map(m => m.key)), "perms with demo/platform:", JSON.stringify((j.permissions ?? []).filter(p => /^(demo|platform)\./.test(p))));
}
