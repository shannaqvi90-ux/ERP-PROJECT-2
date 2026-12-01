import { session } from './lib.mjs';
const A = await session('admin@alnoor.example');
const r = await A.get('/api/contacts/contacts?take=5&skip=500&sort=nameEn');
for (const c of r.j.items) console.log(c.id, c.kind, c.nameEn, '|', c.nameAr);
