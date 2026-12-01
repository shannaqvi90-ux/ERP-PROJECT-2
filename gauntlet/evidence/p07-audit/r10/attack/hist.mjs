import { session } from './lib.mjs';
const [id, lang = 'en'] = process.argv.slice(2);
const A = await session(lang === 'ar' ? 'admin.ar@alnoor.example' : 'admin@alnoor.example', lang);
const h = await A.get(`/api/audit/records/${id}?type=contacts.contacts`);
console.log('typed', h.s, h.j.items.length); for (const i of h.j.items) console.log(' ', i.occurredAt, i.actorName, i.actorKind, i.action, JSON.stringify(i.changes).slice(0, 300));
const h2 = await A.get(`/api/audit/records/${id}`);
console.log('untyped', h2.s, h2.j.items.length); for (const i of h2.j.items) console.log(' ', i.occurredAt, i.actorName, i.action, JSON.stringify(i.changes).slice(0, 200));
const l = await A.get(`/api/audit/log?filter=${encodeURIComponent(`recordId eq '${id}'`)}`);
console.log('log rows of the record', l.s, l.j.total); for (const i of l.j.items) console.log(' ', i.recordType, i.record, '|', i.fieldNames ?? i.fields, '|', i.changes);
