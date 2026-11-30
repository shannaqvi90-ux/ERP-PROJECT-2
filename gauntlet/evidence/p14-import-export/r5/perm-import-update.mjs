// Critic p14 r5: can a user who may only CREATE contacts (not update them) change existing contacts through an import with onDuplicate=update?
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
const tag = 'R5' + Date.now();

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

// r5 additions: dry run, fields' canUpdate, the background (job) path with a file over 5,000 rows, and a user who holds update.
r = await call(u, 'GET', `${C}/fields`);
console.log('create-only user, fields canUpdate:', r.status, (await r.json()).canUpdate);
r = await call(admin, 'GET', `${C}/fields`);
console.log('admin, fields canUpdate:', r.status, (await r.json()).canUpdate);
r = await call(u, 'POST', `${C}/imports`, csv, { 'X-File-Name': `update-dry-${tag}.csv`, 'Content-Type': 'text/csv' });
const up2 = await r.json();
r = await call(u, 'POST', `${C}/imports/${up2.id}/run`, { dryRun: true, onError: 'skip', onDuplicate: 'update' });
const dry = await r.json();
console.log('create-only user, DRY run onDuplicate=update:', r.status, 'status', dry.status, 'updated', dry.rowsUpdated, 'dup', dry.rowsDuplicate);
// after a dry run the session carries onDuplicate=update; a real run that leaves onDuplicate out:
r = await call(u, 'POST', `${C}/imports/${up2.id}/run`, { dryRun: false, onError: 'skip' });
const after2 = await r.json();
console.log('create-only user, real run after the update dry run, onDuplicate omitted:', r.status, 'imported', after2.rowsImported, 'updated', after2.rowsUpdated, 'dup', after2.rowsDuplicate);
// big file: background job path
let big = `Name,Email,City,Notes\r\nVictim ${tag} LLC,${victimEmail},Hacked By Job,changed by a background import\r\n`;
for (let i = 0; i < 5200; i++) big += `Filler ${tag} ${i},filler.${i}.${tag.toLowerCase()}@example.ae,Ajman,filler\r\n`;
r = await call(u, 'POST', `${C}/imports`, big, { 'X-File-Name': `update-big-${tag}.csv`, 'Content-Type': 'text/csv' });
const up3 = await r.json();
console.log('create-only user, big upload', r.status, up3.rowCount);
r = await call(u, 'POST', `${C}/imports/${up3.id}/run`, { dryRun: false, onError: 'skip', onDuplicate: 'update' });
console.log('create-only user, BIG run onDuplicate=update:', r.status, (await r.text()).slice(0, 200));
r = await call(admin, 'GET', `/api/contacts/contacts/${victim.id}`);
const after3 = await r.json();
console.log('victim after all create-only attempts:', after3.nameEn, '| city', after3.city, '| notes', after3.notes);
console.log(after3.city === 'Dubai' && after3.notes === 'original notes' ? 'RESULT r5: UNCHANGED (refused)' : 'RESULT r5: CHANGED');
// a user who holds update too: the update must work (no over-blocking)
r = await call(admin, 'POST', '/api/identity/roles', { nameEn: `Updater ${tag}`, nameAr: `محدث ${tag}`, permissions: ['contacts.contacts.read', 'contacts.contacts.create', 'contacts.contacts.update'] });
const role2 = await r.json();
const email2 = `updater.${tag.toLowerCase()}@alnoor.example`;
r = await call(admin, 'POST', '/api/identity/users', { email: email2, displayName: `Updater ${tag}`, language: 'en', password: pw, roleIds: [role2.id], mustChangePassword: false });
const u2 = await signIn(email2, pw);
r = await call(u2, 'GET', `${C}/fields`);
console.log('updater, fields canUpdate:', r.status, (await r.json()).canUpdate);
r = await call(u2, 'POST', `${C}/imports`, csv.replace('Hacked City', 'Fujairah'), { 'X-File-Name': `update-ok-${tag}.csv`, 'Content-Type': 'text/csv' });
const up4 = await r.json();
r = await call(u2, 'POST', `${C}/imports/${up4.id}/run`, { dryRun: false, onError: 'skip', onDuplicate: 'update' });
const run4 = await r.json();
console.log('updater, run onDuplicate=update:', r.status, 'updated', run4.rowsUpdated);
r = await call(admin, 'GET', `/api/contacts/contacts/${victim.id}`);
console.log('victim after the updater:', (await r.json()).city);
