// Critic p07 r10: each filter the spec names (user, record type, record, field, date) on the audit log, en and ar.
import { session } from './lib.mjs';
for (const [email, lang] of [['admin@alnoor.example', 'en'], ['admin.ar@alnoor.example', 'ar']]) {
  const A = await session(email, lang);
  const me = (await A.get('/api/audit/actors?search=' + encodeURIComponent(lang === 'ar' ? 'فاطمة الزعابي' : 'Mariam Al Mansoori'))).j[0];
  const fs = [`actorId eq '${me.id}'`, "recordType eq 'contacts.contacts'", "record contains 'Al Romaithi'", "fields eq 'job_title'", "occurredAt ge '2026-11-30T21:49:00Z' and occurredAt le '2026-11-30T22:00:00Z'",
    `actorId eq '${me.id}' and recordType eq 'contacts.contacts' and fields eq 'job_title'`];
  for (const f of fs) { const t = Date.now(); const r = await A.get(`/api/audit/log?take=3&filter=${encodeURIComponent(f)}`); console.log(lang, r.s, Date.now() - t + 'ms', 'total', r.j?.total, '|', f, '|', (r.j?.items?.[0]?.changes || r.t).slice(0, 110)); }
}
