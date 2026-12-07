// critic p06 r10: permission probe of the report surface. A clerk with identity.users.read + reports.catalog.read only.
const BASE = 'http://localhost:20670', PW = 'Demo-Pass-2026';
async function signIn(email, pw = PW) { const r = await fetch(BASE + '/api/auth/sign-in', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Erp-Request': '1' }, body: JSON.stringify({ email, password: pw, issueToken: true }) }); const j = await r.json(); if (!j.token) throw new Error(JSON.stringify(j)); return j.token; }
const H = t => ({ Authorization: 'Bearer ' + t, 'X-Erp-Request': '1', 'Content-Type': 'application/json' });
const req = async (t, m, p, b) => { const r = await fetch(BASE + p, { method: m, headers: H(t), body: b ? JSON.stringify(b) : undefined }); const tx = await r.text(); return { s: r.status, tx }; };
const admin = await signIn('admin@alnoor.example');
const roles = JSON.parse((await req(admin, 'GET', '/api/identity/roles?take=100')).tx).items;
let clerkRole = roles.find(r => r.nameEn === 'Critic r10 users reader');
if (!clerkRole) clerkRole = JSON.parse((await req(admin, 'POST', '/api/identity/roles', { nameEn: 'Critic r10 users reader', nameAr: 'قارئ المستخدمين ناقد', permissions: ['identity.users.read', 'reports.catalog.read'] })).tx);
const email = 'critic.r10.clerk@alnoor.example';
const u = await req(admin, 'POST', '/api/identity/users', { email, displayName: 'Critic Clerk', language: 'en', password: PW, mustChangePassword: false, roleIds: [clerkRole.id] });
console.log('create user', u.s);
const c = await signIn(email);
const roleNames = roles.map(r => r.nameEn).filter(n => n && n.length > 4);
console.log('roles endpoint for clerk', (await req(c, 'GET', '/api/identity/roles')).s);
const cat = JSON.parse((await req(c, 'GET', '/api/reports/catalog')).tx);
console.log('clerk catalog reports', cat.items.map(i => i.key), 'lists', cat.lists.map(l => l.key));
let n = 0, bad = 0;
for (const path of ['/api/reports/lists/identity.users?format=csv', '/api/reports/lists/identity.users?format=json', '/api/reports/lists/identity.users?format=csv&columns=displayName,email,roleIds', '/api/reports/lists/identity.users?format=json&columns=displayName,roleIds&search=admin', '/api/reports/lists/identity.users?format=csv&groupBy=roleIds',
  '/api/reports/run/identity.usersByRole?format=json', '/api/reports/run/identity.roleSummary?format=json', '/api/reports/lists/identity.roles?format=csv', '/api/reports/lists/tenancy.companies?format=csv', '/api/reports/lists/audit.log?format=csv', '/api/reports/run/tenancy.companyProfile?format=json&company=' + 'x', '/api/reports/lists/contacts.contacts?format=json']) {
  const r = await req(c, 'GET', path); n++;
  const hits = roleNames.filter(rn => r.tx.includes(rn) && rn !== 'Critic r10 users reader');
  if (r.s === 200 && hits.length) { bad++; console.log('ROLE NAMES SHOWN', path, hits.slice(0, 4)); }
  console.log(r.s, path, r.tx.length);
}
console.log({ n, bad });
