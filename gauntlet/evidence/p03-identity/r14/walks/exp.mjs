import { session } from './api.mjs';
const a = await session('admin@alnoor.example');
const o = (await a.call('GET', '/api/openapi/v1.json')).j;
for (const [p, v] of Object.entries(o.paths)) if (/export|jobs/.test(p)) for (const m of Object.keys(v)) console.log(m.toUpperCase(), p, (v[m].summary||'').slice(0,120));
