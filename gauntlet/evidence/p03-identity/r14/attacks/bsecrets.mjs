import { session } from '../walks/api.mjs';
const B = await session('admin@gulfsteel.example');
const u = (await B.call('GET', '/api/identity/users?take=50')).j.items; const r = (await B.call('GET', '/api/identity/roles?take=50')).j.items;
console.log(['gulfsteel.example', 'zzcanaryb', 'zzfile', B.tenant.id, ...u.map((x) => x.id), ...r.map((x) => x.id)].join('\n'));
