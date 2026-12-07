import { session } from './api.mjs';
const a = await session('admin.ar@alnoor.example');
for (const l of ['identity.users', 'identity.roles']) { const r = await a.call('GET', `/api/lists/${l}/views`); console.log(l, r.s, r.t.slice(0, 600)); }
