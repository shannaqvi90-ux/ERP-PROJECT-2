import { session } from './lib.mjs';
const A = await session('admin@alnoor.example'); const B = await session('admin@gulfsteel.example');
for (const [n, s] of [['A', A], ['B', B]]) { const r = await s.get(`/api/audit/log?take=5&search=${encodeURIComponent('company-seal-4.png')}`); console.log(n, r.s, r.j?.total, (r.j?.items || []).map(i => i.id + ' ' + i.record).join(' | ')); }
