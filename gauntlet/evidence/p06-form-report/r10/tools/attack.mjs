// critic p06 r10: tenant B (gulfsteel) attacks tenant A (alnoor) through every report and printable list.
const BASE = process.env.BASE || 'http://localhost:20650';
const PW = process.env.PW || 'Demo-Pass-2026';
async function signIn(email) {
  const r = await fetch(BASE + '/api/auth/sign-in', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Erp-Request': '1' }, body: JSON.stringify({ email, password: PW, issueToken: true }) });
  if (!r.ok) throw new Error('sign-in ' + email + ' ' + r.status + ' ' + await r.text());
  return (await r.json()).token;
}
const hdr = (t, extra = {}) => ({ Authorization: 'Bearer ' + t, 'X-Erp-Request': '1', ...extra });
async function get(t, path, extra) { const r = await fetch(BASE + path, { headers: hdr(t, extra) }); const buf = Buffer.from(await r.arrayBuffer()); return { status: r.status, buf, text: buf.toString('utf8'), type: r.headers.get('content-type') }; }
const A = await signIn('admin@alnoor.example');
const B = await signIn('admin@gulfsteel.example');
const catA = JSON.parse((await get(A, '/api/reports/catalog')).text);
const catB = JSON.parse((await get(B, '/api/reports/catalog')).text);
// A's identifiers
const ids = new Set(); const markers = new Set(['@alnoor.example']);
for (const ep of ['/api/tenancy/companies?take=50', '/api/tenancy/branches?take=50', '/api/identity/roles?take=50', '/api/identity/users?take=50', '/api/contacts/contacts?take=50', '/api/numbering/sequences?take=50', '/api/jobs/jobs?take=20']) {
  const r = await get(A, ep); if (r.status !== 200) { console.log('A list', ep, r.status); continue; }
  for (const row of JSON.parse(r.text).items || []) { ids.add(row.id); for (const k of ['code', 'legalNameEn', 'legalNameAr', 'email']) if (row[k] && String(row[k]).length > 5) markers.add(String(row[k])); }
}
// B's own baseline must not contain markers
const ownB = (await get(B, '/api/identity/users?take=200')).text;
for (const m of [...markers]) if (ownB.includes(m)) { markers.delete(m); console.log('marker in B own data, dropped', m); }
console.log('A ids', ids.size, 'markers', [...markers].slice(0, 12));
let leaks = 0, requests = 0; const statuses = {};
const idList = [...ids];
const check = (label, r) => {
  requests++; statuses[r.status] = (statuses[r.status] || 0) + 1;
  let text = r.text;
  for (const m of markers) if (text.includes(m)) { leaks++; console.log('LEAK', label, r.status, m); return; }
  for (const id of idList) if (text.includes(id)) { if (r.status === 200) { leaks++; console.log('LEAK-ID', label, r.status, id); return; } }
};
const headerSets = [{}, { 'X-Tenant-Id': 'alnoor' }, { 'X-Company-Id': idList[0] }, { 'X-Branch-Id': idList[1] }];
for (const rep of catB.items) {
  const params = rep.parameters || [];
  for (const fmt of ['json', 'csv']) for (const lang of ['en', 'ar']) for (const h of headerSets) {
    // each lookup parameter with each A id
    const lookups = params.filter(p => p.lookupEndpoint);
    if (lookups.length === 0) { const r = await get(B, `/api/reports/run/${rep.key}?format=${fmt}&language=${lang}`, h); check(rep.key, r); continue; }
    for (const p of lookups) for (const id of idList.slice(0, 40)) {
      const r = await get(B, `/api/reports/run/${rep.key}?format=${fmt}&language=${lang}&${p.key || p.name}=${id}`, h); check(`${rep.key} ${p.key || p.name}=${id} ${fmt} ${JSON.stringify(h)}`, r);
    }
  }
}
for (const l of catB.lists) {
  for (const lang of ['en', 'ar']) for (const q of ['&search=Noor', '&search=alnoor', '&search=' + encodeURIComponent('النور'), `&filter=${encodeURIComponent('companyId eq ' + idList[0])}`, '&tenantId=alnoor', `&companyId=${idList[0]}`, `&search=${idList[2]}`]) for (const h of headerSets) for (const fmt of ['json', 'csv']) {
    const r = await get(B, `${l.path}?format=${fmt}&language=${lang}${q}`, h); check(`${l.key} ${fmt} ${q} ${JSON.stringify(h)}`, r);
  }
  // whole selection, after A printed the same
  for (const fmt of ['csv', 'json']) { await get(A, `${l.path}?format=${fmt}&language=en`); const r = await get(B, `${l.path}?format=${fmt}&language=en`); check(`${l.key} whole ${fmt}`, r); }
}
console.log(JSON.stringify({ requests, leaks, statuses, reports: catB.items.map(r => r.key), lists: catB.lists.map(l => l.key) }));
