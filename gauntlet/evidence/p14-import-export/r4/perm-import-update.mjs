// Critic p14 r4: can a user who may only CREATE contacts (not update them) change existing contacts through an import with onDuplicate=update?
// Usage: BASE=http://localhost:21450 node perm-import-update.mjs
const BASE = process.env.BASE || 'http://localhost:21450';
const PW = process.env.PW || 'Demo-Pass-2026';
const sleep = ms => new Promise(r => setTimeout(r, ms));
async function signIn(email, password = PW) {
  for (let i = 0; i < 5; i++) {
    const r = await fetch(BASE + '/api/auth/sign-in', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Erp-Request': '1' }, body: JSON.stringify({ email, password, issueToken: true }) });
    if (r.status === 429) { await sleep(5000); continue; }
    const j = await r.json();
    if (!j.token) throw new Error('sign-in failed ' + email + ' ' + JSON.stringify(j));
    return { token: j.token };
  }
}
function call(s, method, path, body, extra = {}) {
  const headers = { 'X-Erp-Request': '1', Authorization: `Bearer ${s.token}`, ...extra };
  let payload;
  if (typeof body === 'string') payload = body;
  else if (body !== undefined) { headers['Content-Type'] = 'application/json'; payload = JSON.stringify(body); }
  return fetch(BASE + path, { method, headers, body: payload });
}
const C = '/api/importexport/contacts.contacts';
const admin = await signIn('admin@alnoor.example');
const tag = 'R4' + Date.now();

// A role that may read and create contacts, but not update them.
let r = await call(admin, 'POST', '/api/identity/roles', { nameEn: `Create only ${tag}`, nameAr: `إنشاء فقط ${tag}`, permissions: ['contacts.contacts.read', 'contacts.contacts.create'] });
const role = await r.json();
console.log('role', r.status, role.id, role.permissions);
const email = `createonly.${tag.toLowerCase()}@alnoor.example`;
const pw = 'Critic-Pass-2026-x!';
r = await call(admin, 'POST', '/api/identity/users', { email, displayName: `Create only ${tag}`, language: 'en', password: pw, roleIds: [role.id], mustChangePassword: false });
const user = await r.json();
console.log('user', r.status, user.id ?? JSON.stringify(user).slice(0, 300));

// A contact made by the admin; its e-mail is the match key.
const victimEmail = `victim.${tag.toLowerCase()}@example.ae`;
r = await call(admin, 'POST', '/api/contacts/contacts', { kind: 'organisation', nameEn: `Victim ${tag} LLC`, email: victimEmail, phone: '+971 4 111 2222', city: 'Dubai', country: 'AE', defaultCurrency: 'AED', notes: 'original notes' });
const victim = await r.json();
console.log('victim contact', r.status, victim.id, victim.nameEn, victim.city, victim.notes);

const u = await signIn(email, pw);
// Direct update must be refused for this user.
r = await call(u, 'PUT', `/api/contacts/contacts/${victim.id}`, { ...victim, city: 'Sharjah', version: victim.version });
console.log('create-only user, direct PUT /api/contacts/contacts/{id}:', r.status);

// The same change through the import.
const csv = `Name,Email,City,Notes\r\nVictim ${tag} LLC,${victimEmail},Hacked City,changed by an import of a user without contacts.contacts.update\r\n`;
r = await call(u, 'POST', `${C}/imports`, csv, { 'X-File-Name': `update-${tag}.csv`, 'Content-Type': 'text/csv' });
const up = await r.json();
console.log('create-only user, upload', r.status, up.id, (up.columns || up.mapping || []).length ?? '');
r = await call(u, 'POST', `${C}/imports/${up.id}/run`, { dryRun: false, onError: 'skip', onDuplicate: 'update' });
const run = await r.json();
console.log('create-only user, run onDuplicate=update:', r.status, 'status', run.status, 'imported', run.rowsImported, 'updated', run.rowsUpdated, 'dup', run.rowsDuplicate, 'failed', run.rowsFailed);
r = await call(admin, 'GET', `/api/contacts/contacts/${victim.id}`);
const after = await r.json();
console.log('victim after (read by admin):', after.nameEn, '| city', after.city, '| notes', after.notes, '| updatedBy', after.updatedBy, '| user id', user.id);
console.log(after.city === 'Hacked City' ? 'RESULT: CHANGED by a user who may not update contacts' : 'RESULT: not changed');
