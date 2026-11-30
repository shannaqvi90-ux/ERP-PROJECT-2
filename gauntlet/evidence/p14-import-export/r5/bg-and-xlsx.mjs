// Critic p14 r5: (1) an XLSX file (the list's own Excel export, Government filter) imported back as a dry run (mapping by header, duplicates found);
// (2) a 5,600-row CSV imported for real by the administrator through the background job, polled to the end.
const BASE = process.env.BASE || 'http://localhost:21450';
const sleep = ms => new Promise(r => setTimeout(r, ms));
const s = { token: (await (await fetch(BASE + '/api/auth/sign-in', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Erp-Request': '1' }, body: JSON.stringify({ email: 'admin@alnoor.example', password: 'Demo-Pass-2026', issueToken: true }) })).json()).token };
const call = (method, path, body, extra = {}) => { const headers = { 'X-Erp-Request': '1', Authorization: `Bearer ${s.token}`, ...extra }; let payload = body; if (body && !(body instanceof Uint8Array) && typeof body !== 'string') { headers['Content-Type'] = 'application/json'; payload = JSON.stringify(body); } return fetch(BASE + path, { method, headers, body: payload }); };
const C = '/api/importexport/contacts.contacts';
const filter = encodeURIComponent(JSON.stringify([{ field: 'tags', op: 'contains', value: 'Government' }]));
let r = await call('GET', `/api/reports/lists/contacts.contacts?columns=nameEn,kind,email,phone,city,tags&format=xlsx&language=en&numerals=latn&filter=tags%20contains%20%27Government%27`);
const xlsx = new Uint8Array(await r.arrayBuffer());
console.log('list xlsx export', r.status, xlsx.length, 'bytes');
r = await call('POST', `${C}/imports`, xlsx, { 'X-File-Name': 'government.xlsx', 'Content-Type': 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' });
let up = await r.json();
console.log('xlsx upload', r.status, 'rows', up.rowCount, 'columns', (up.columns || []).map(c => `${c.header}->${c.field}`).join(', '));
r = await call('POST', `${C}/imports/${up.id}/run`, { dryRun: true, onError: 'skip' });
let res = await r.json();
for (let i = 0; i < 120 && (res.status === 'running' || res.status === 'queued'); i++) { await sleep(2000); res = await (await call('GET', `${C}/imports/${up.id}`)).json(); }
console.log('xlsx dry run', r.status, res.status, 'checked', res.rowsChecked, 'valid', res.rowsValid, 'duplicates', res.rowsDuplicate, 'failed', res.rowsFailed);
await call('DELETE', `${C}/imports/${up.id}`);
const tag = 'BG' + Date.now();
let csv = 'Name,Email,City\r\n';
for (let i = 0; i < 5600; i++) csv += `Bulk ${tag} ${i} LLC,bulk.${i}.${tag.toLowerCase()}@example.ae,Ajman\r\n`;
r = await call('POST', `${C}/imports`, csv, { 'X-File-Name': `bulk-${tag}.csv`, 'Content-Type': 'text/csv' });
up = await r.json();
console.log('big upload', r.status, 'rows', up.rowCount);
const t0 = Date.now();
r = await call('POST', `${C}/imports/${up.id}/run`, { dryRun: false, onError: 'skip' });
res = await r.json();
console.log('big run answer', r.status, res.status, 'job', res.jobId ?? '');
const seen = new Set();
for (let i = 0; i < 300 && !['completed', 'failed'].includes(res.status); i++) { await sleep(1000); res = await (await call('GET', `${C}/imports/${up.id}`)).json(); seen.add(`${res.status}:${res.rowsChecked ?? ''}:${res.progressPercent ?? ''}`); }
console.log('big run states seen', [...seen].slice(0, 12).join(' '));
console.log('big run end', res.status, 'imported', res.rowsImported, 'failed', res.rowsFailed, 'seconds', ((Date.now() - t0) / 1000).toFixed(1));
const list = await (await call('GET', `/api/contacts/contacts?search=${encodeURIComponent(tag)}&take=1`)).json();
console.log('contacts found with the tag', list.total ?? list.totalCount ?? JSON.stringify(list).slice(0, 120));
