import { session } from './api.mjs';
const a = await session('admin@alnoor.example');
const id = process.argv[2];
for (const p of [`/api/identity/users/${id}`, `/api/identity/users/${id}/default-company`, `/api/identity/users/${id}/access`]) { const r = await a.call('GET', p); console.log(p, r.s, r.t.slice(0, 500)); }
