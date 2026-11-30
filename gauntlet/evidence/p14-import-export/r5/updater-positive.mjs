// Critic p14 r5: a user who holds contacts.contacts.update can still update through an import (no over-blocking); fresh victim.
const BASE = process.env.BASE || 'http://localhost:21450';
const PW = 'Demo-Pass-2026';
const sleep = ms => new Promise(r => setTimeout(r, ms));
async function signIn(email, password = PW) { for (let i = 0; i < 5; i++) { const r = await fetch(BASE + '/api/auth/sign-in', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Erp-Request': '1' }, body: JSON.stringify({ email, password, issueToken: true }) }); if (r.status === 429) { await sleep(5000); continue; } const j = await r.json(); if (!j.token) throw new Error(JSON.stringify(j)); return { token: j.token }; } }
function call(s, method, path, body, extra = {}) { const headers = { 'X-Erp-Request': '1', Authorization: `Bearer ${s.token}`, ...extra }; let payload; if (typeof body === 'string') payload = body; else if (body !== undefined) { headers['Content-Type'] = 'application/json'; payload = JSON.stringify(body); } return fetch(BASE + path, { method, headers, body: payload }); }
const C = '/api/importexport/contacts.contacts';
const admin = await signIn('admin@alnoor.example');
const tag = 'P5' + Date.now();
let r = await call(admin, 'POST', '/api/identity/roles', { nameEn: `Updater ${tag}`, nameAr: `محدث ${tag}`, permissions: ['contacts.contacts.read', 'contacts.contacts.create', 'contacts.contacts.update'] });
const role = await r.json();
const email = `upd.${tag.toLowerCase()}@alnoor.example`, pw = 'Critic-Pass-2026-x!';
await call(admin, 'POST', '/api/identity/users', { email, displayName: `Updater ${tag}`, language: 'en', password: pw, roleIds: [role.id], mustChangePassword: false });
const victimEmail = `pv.${tag.toLowerCase()}@example.ae`;
r = await call(admin, 'POST', '/api/contacts/contacts', { kind: 'organisation', nameEn: `Positive ${tag} LLC`, email: victimEmail, city: 'Dubai', country: 'AE', defaultCurrency: 'AED', notes: 'n0' });
const victim = await r.json();
const u = await signIn(email, pw);
const csv = `Name,Email,City\r\nPositive ${tag} LLC,${victimEmail},Fujairah\r\n`;
r = await call(u, 'POST', `${C}/imports`, csv, { 'X-File-Name': `pos-${tag}.csv`, 'Content-Type': 'text/csv' });
const up = await r.json();
r = await call(u, 'POST', `${C}/imports/${up.id}/run`, { dryRun: false, onError: 'skip', onDuplicate: 'update' });
const run = await r.json();
console.log('updater run:', r.status, run.status, 'imported', run.rowsImported, 'updated', run.rowsUpdated, 'failed', run.rowsFailed, JSON.stringify(run.issues ?? '').slice(0, 300));
r = await call(admin, 'GET', `/api/contacts/contacts/${victim.id}`);
const after = await r.json();
console.log('city after:', after.city, after.city === 'Fujairah' ? 'RESULT: update works for a holder of update' : 'RESULT: NOT updated');
