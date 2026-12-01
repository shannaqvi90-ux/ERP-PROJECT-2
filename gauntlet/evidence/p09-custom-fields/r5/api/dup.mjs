// Same English label twice on one kind of record.
import { signIn, call } from './lib.mjs';
const A = await signIn('admin@alnoor.example');
const r = await call(A, 'POST', '/api/customfields/fields', { recordType: 'contacts.contacts', labelEn: 'Incoterm R5E', labelAr: 'شروط التسليم R5E', type: 'text' });
console.log('second field with label Incoterm R5E', r.s, r.s < 300 ? r.j.key : r.t.slice(0, 300));
if (r.s < 300) { const g = await call(A, 'GET', '/api/customfields/fields/' + r.j.id); const x = await call(A, 'PUT', '/api/customfields/fields/' + r.j.id, { labelEn: g.j.labelEn, labelAr: g.j.labelAr, isActive: false, version: g.j.version }); console.log('switched off', x.s); }
