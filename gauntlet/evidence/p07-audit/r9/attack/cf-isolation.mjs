// r9 critic: the new surface (custom fields in the audit log's Fields filter): tenant B gets a field with a marker label;
// tenant A's audit-log definition, filter, and change rows must never show it.
import { session } from './lib.mjs';
const A = await session('admin@alnoor.example');
const B = await session('admin@gulfsteel.example');
console.log('sign-in', A.status, B.status);
const mark = 'Zqxv Gulf Marker ' + Date.now().toString(36);
let bf = await B.get('/api/customfields/fields?take=200');
console.log('B fields before', bf.s, (bf.j?.items || []).map(f => f.key + '=' + f.labelEn).join(', '));
const made = await B.post('/api/customfields/fields', { recordType: 'contacts.contacts', labelEn: mark, labelAr: 'علامة الخليج ' + mark.slice(-6), type: 'text', required: false, searchable: true });
console.log('B create field', made.s, made.j?.key, made.t.slice(0, 200));
const bKey = made.j?.key;
// Set the field on a B contact so B has an audit row for custom_fields.<key>.
const bc = (await B.get('/api/contacts/contacts?take=1')).j.items[0];
const bd = (await B.get(`/api/contacts/contacts/${bc.id}`)).j;
const put = await B.put(`/api/contacts/contacts/${bc.id}`, { ...bd, creditLimitAmount: bd.creditLimit?.amount ?? null, creditLimitCurrency: bd.creditLimit?.currency ?? null, creditLimitExchangeRate: bd.creditLimit?.exchangeRate ?? null, customFields: { ...(bd.customFields || {}), [bKey]: 'gulf secret value ' + mark.slice(-6) } });
console.log('B set value', put.s, put.t.slice(0, 160));
const bLog = await B.get(`/api/audit/log?take=5&filter=${encodeURIComponent(`fields eq 'custom_fields.${bKey}'`)}`);
console.log('B own log by its field', bLog.s, bLog.j?.total, JSON.stringify(bLog.j?.items?.[0] ?? null).slice(0, 300));
const markers = [mark, bKey, 'gulf secret value', bc.id, ...(bLog.j?.items || []).map(i => i.id)].filter(Boolean);
let n = 0, leaks = 0; const st = {};
const check = (label, r) => { n++; st[r.s] = (st[r.s] || 0) + 1; const hit = markers.find(m => r.t.includes(m)); if (hit) { leaks++; console.log('LEAK', label, r.s, hit); } if (r.s >= 500) console.log('5xx', label, r.t.slice(0, 200)); };
for (const lang of ['en', 'ar']) {
  const A2 = await session('admin@alnoor.example', lang);
  check('A definition ' + lang, await A2.get('/api/lists/audit.log/definition'));
  check('A definition contacts ' + lang, await A2.get('/api/lists/contacts.contacts/definition'));
}
check('A filter B key', await A.get(`/api/audit/log?filter=${encodeURIComponent(`fields eq 'custom_fields.${bKey}'`)}`));
check('A filter B key group', await A.get(`/api/audit/log?groupBy=fields&filter=${encodeURIComponent(`fields eq 'custom_fields.${bKey}'`)}`));
check('A search marker', await A.get(`/api/audit/log?search=${encodeURIComponent(mark)}`));
check('A search value', await A.get(`/api/audit/log?search=${encodeURIComponent('gulf secret value')}`));
check('A group fields', await A.get(`/api/audit/log?groupBy=fields&take=200`));
check('A history of B contact', await A.get(`/api/audit/records/${bc.id}?type=contacts.contacts`));
check('A history of B contact no type', await A.get(`/api/audit/records/${bc.id}`));
for (const i of (bLog.j?.items || [])) check('A change of B by id', await A.get(`/api/audit/log/${i.id}`));
for (const fmt of ['csv', 'xlsx', 'pdf']) {
  const r = await A.get(`/api/reports/lists/audit.log?format=${fmt}&filter=${encodeURIComponent(`fields eq 'custom_fields.${bKey}'`)}`);
  check('A export ' + fmt, r); console.log('A export', fmt, r.s, r.t.length);
}
// the B rows of the folded kind (customfields.field_values) by id through A
const bRaw = await B.get(`/api/audit/records/${bc.id}`);
for (const i of (bRaw.j?.items || []).slice(0, 10)) { markers.push(i.id); check('A change by B history id', await A.get(`/api/audit/log/${i.id}`)); }
console.log(`requests ${n}, leaks ${leaks}, statuses ${JSON.stringify(st)}`);
// clean-up: deactivate B's marker field (fields are deactivated, not deleted)
if (made.j?.id) { const f = (await B.get(`/api/customfields/fields/${made.j.id}`)).j; const u = await B.put(`/api/customfields/fields/${made.j.id}`, { ...f, isActive: false }); console.log('B field deactivated', u.s); }
