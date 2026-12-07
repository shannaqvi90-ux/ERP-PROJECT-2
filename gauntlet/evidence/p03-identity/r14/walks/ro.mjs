import { session } from './api.mjs';
const a = await session('admin@alnoor.example');
const r = (await a.call('GET', '/api/identity/roles?take=50')).j.items.find((x) => x.nameEn === 'Read-only');
console.log(r.permissions.join(', '));
const v = await session('viewer@alnoor.example');
for (const [m,p] of [['GET','/api/importexport/tenant-exports'],['POST','/api/importexport/tenant-exports']]) { const x = await v.call(m,p, m==='POST'?{}:undefined); console.log('viewer', m, p, x.s, x.t.slice(0,120)); }
