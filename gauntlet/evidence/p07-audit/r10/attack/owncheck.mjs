// Critic p07 r10: is each "LEAK" text (tenant B's record name found in tenant A's answers) also tenant A's OWN data?
import { session } from './lib.mjs';
import fs from 'node:fs';
const A = await session('admin@alnoor.example', 'en');
for (const t of fs.readFileSync('leak-texts.txt', 'utf8').split('\n').filter(Boolean)) {
  const c = await A.get(`/api/contacts/contacts?take=5&search=${encodeURIComponent(t)}`);
  const l = await A.get(`/api/audit/log?take=200&filter=${encodeURIComponent(`record contains '${t}'`)}`);
  const rows = l.j.items.filter(i => (i.record || '').includes(t));
  // Each matching A row's record must be one of A's own records: fetch its history as A (RLS-scoped).
  const own = [];
  for (const r of rows.slice(0, 3)) own.push((await A.get(`/api/audit/log/${r.id}`)).s);
  console.log(JSON.stringify(t), 'A contacts with it', c.j?.items?.filter(x => x.nameEn === t).length ?? '-', '| A log rows', rows.length, rows.slice(0, 2).map(r => r.recordType + ':' + r.recordId).join(' '), '| A reads them by id', own.join(','));
}
