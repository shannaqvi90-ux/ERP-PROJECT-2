// Critic p03 r14: tenant A's full export (worker job) must hold none of tenant B's identity data (B's canary user, role and user file from the attacks).
import { session } from '../walks/api.mjs';
import fs from 'node:fs'; import { execFileSync } from 'node:child_process';
const out = []; const log = (s) => { out.push(s); console.log(s); };
const A = await session('admin@alnoor.example'), B = await session('admin@gulfsteel.example');
const bUsers = (await B.call('GET', '/api/identity/users?take=50')).j.items;
const secrets = ['gulfsteel.example', ...bUsers.map((u) => u.id), B.tenant.id, 'zzcanaryb', 'zzfile'];
const st = await A.call('POST', '/api/importexport/tenant-exports', {});
log(`A start export ${st.s} ${st.t.slice(0, 200)}`);
const id = st.j?.id;
let e;
for (let i = 0; i < 160; i++) { e = await A.call('GET', `/api/importexport/tenant-exports/${id}`); if (!/queued|running|pending/i.test(e.j?.state ?? e.j?.status ?? '')) break; await new Promise((r) => setTimeout(r, 3000)); }
log(`export state ${e.s} ${e.t.slice(0, 400)}`);
const dl = await fetch(process.env.BASE + `/api/importexport/tenant-exports/${id}/download`, { method: 'POST', headers: { authorization: 'Bearer ' + A.token, 'X-Erp-Request': '1' } });
const buf = Buffer.from(await dl.arrayBuffer());
const zip = process.env.SCR + '/c-p03-r14-export.zip'; fs.writeFileSync(zip, buf);
log(`download ${dl.status} bytes ${buf.length}`);
const list = execFileSync('unzip', ['-l', zip]).toString(); log(list.split('\n').slice(0, 40).join('\n'));
const text = execFileSync('unzip', ['-p', zip], { maxBuffer: 2e9 }).toString('utf8');
for (const s of secrets) if (s && text.includes(s)) log(`LEAK: export contains ${s}`);
log(`checked ${secrets.length} B secrets in ${text.length} chars; holds A admin: ${text.includes('admin@alnoor.example')}`);
const bt = await B.call('GET', `/api/importexport/tenant-exports/${id}`); log(`B reads A's export ${bt.s}`);
const bd = await B.call('POST', `/api/importexport/tenant-exports/${id}/download`); log(`B downloads A's export ${bd.s}`);
const bj = await B.call('GET', `/api/jobs/jobs/${e.j?.jobId ?? id}`); log(`B reads A's export job ${bj.s}`);
fs.writeFileSync(new URL('./full-export.txt', import.meta.url), out.join('\n') + '\n'); fs.unlinkSync(zip);
