import { session } from './lib.mjs';
for (const lang of ['en', 'ar']) {
  const A = await session(lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example', lang);
  for (const p of ['/api/audit/actors?search=', '/api/audit/log?search=', '/api/identity/users?search=', '/api/contacts/contacts?search=', '/api/audit/log?filter=' + encodeURIComponent("record contains '") ])
    for (const q of ['Ali 😀', '😀', '𝓐li', 'فاطمة 😀']) { const r = await A.get(p + encodeURIComponent(q) + (p.includes('filter') ? encodeURIComponent("'") : '')); console.log(lang, r.s, p.slice(0, 40), q, r.s >= 500 ? r.t.slice(0, 160) : ''); }
}
