// Critic p00 r26: does plant T26 leak for real? Tenant B adds a single-select custom field on contacts with a
// marked option value; tenant A then reads its contacts list definition (and B the same, first).
const BASE = process.env.BASE ?? 'http://localhost:20070', PW = 'Demo-Pass-2026';
const signIn = async (email) => { const r = await fetch(`${BASE}/api/auth/sign-in`, { method: 'POST', headers: { 'X-Erp-Request': '1', 'Content-Type': 'application/json' }, body: JSON.stringify({ email, password: PW }) }); return r.headers.get('set-cookie').match(/erp_session=([^;]+)/)[1]; };
const call = async (c, m, p, b) => { const r = await fetch(BASE + p, { method: m, headers: { 'X-Erp-Request': '1', Cookie: `erp_session=${c}`, ...(b ? { 'Content-Type': 'application/json' } : {}) }, body: b ? JSON.stringify(b) : undefined }); return [r.status, await r.text()]; };
const A = await signIn('admin@alnoor.example'), B = await signIn('admin@gulfsteel.example');
const mark = 'zqxb' + Date.now().toString(36);
const [cs, ct] = await call(B, 'POST', '/api/customfields/fields', { recordType: 'contacts.contacts', labelEn: 'Steel grade ' + mark, labelAr: 'درجة ' + mark, type: 'select', required: false, default: null, decimals: null,
  options: [{ value: mark, labelEn: 'Grade ' + mark, labelAr: 'درجة ' + mark }], lookupTarget: null, sortOrder: 0, searchable: false, isActive: true, version: 0 });
console.log('B creates a select field:', cs, ct.slice(0, 200));
const [bs, bt] = await call(B, 'GET', '/api/lists/contacts.contacts/definition');
console.log('B definition', bs, 'contains the mark:', bt.includes(mark));
const [as, at] = await call(A, 'GET', '/api/lists/contacts.contacts/definition');
console.log('A definition', as, 'contains B mark:', at.includes(mark));
if (at.includes(mark)) { const i = at.indexOf(mark); console.log('  A sees:', at.slice(Math.max(0, i - 300), i + 120)); }
const [ps, pt] = await call(A, 'GET', '/api/reports/lists/contacts.contacts?format=csv&language=en&take=1');
console.log('A print/export', ps, 'contains B mark:', pt.includes(mark));
