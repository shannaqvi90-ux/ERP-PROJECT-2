import { session } from './lib.mjs';
const A = await session('admin@alnoor.example', 'en');
for (const f of ["fields eq 'custom_fields.cfCustomerSegment'", "fields eq 'email'", "actorKind eq 'user'", "recordType eq 'contacts.contacts'"]) {
  const t = Date.now(); const r = await A.get(`/api/audit/log?filter=${encodeURIComponent(f)}&sort=-occurredAt&take=100`);
  console.log(f, r.s, Date.now() - t, 'ms total', r.j?.total, 'first', (r.j?.items?.[0]?.changes || '').slice(0, 120));
}
