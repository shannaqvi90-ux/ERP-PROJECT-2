import fs from 'node:fs';
const [email, path, out] = process.argv.slice(2);
const BASE = 'http://localhost:20650';
const r = await fetch(BASE + '/api/auth/sign-in', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Erp-Request': '1' }, body: JSON.stringify({ email, password: 'Demo-Pass-2026', issueToken: true }) });
const t = (await r.json()).token; const s = Date.now();
const res = await fetch(BASE + path, { headers: { Authorization: 'Bearer ' + t, 'X-Erp-Request': '1' } });
const buf = Buffer.from(await res.arrayBuffer()); fs.writeFileSync(out, buf);
console.log(res.status, res.headers.get('content-type'), res.headers.get('content-disposition'), buf.length, 'bytes', Date.now() - s, 'ms');
