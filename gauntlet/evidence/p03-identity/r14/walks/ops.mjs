import { session } from './api.mjs';
const a = await session('admin@alnoor.example');
const o = (await a.call('GET', '/api/openapi/v1.json')).j;
let n = 0; const byMod = {};
for (const [p, v] of Object.entries(o.paths)) for (const m of Object.keys(v)) { if (!['get','post','put','delete','patch'].includes(m)) continue; n++; const mod = p.split('/')[2]; byMod[mod] = (byMod[mod] || 0) + 1; }
console.log('ops', n, JSON.stringify(byMod));
for (const [p, v] of Object.entries(o.paths)) if (p.startsWith('/api/identity') || p.includes('/me') ) for (const m of Object.keys(v)) console.log(m.toUpperCase(), p);
