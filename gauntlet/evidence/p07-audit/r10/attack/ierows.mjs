import { session } from './lib.mjs';
const a = await session('roles.auditor.r7@alnoor.example', 'en');
const l = await a.get(`/api/audit/log?take=20&filter=${encodeURIComponent("recordType eq 'importexport.import_sessions' or recordType eq 'importexport.import_files' or recordType eq 'importexport.export_files' or recordType eq 'importexport.import_mappings'")}`);
console.log(l.s, l.t.slice(0,200));
const all = await a.get('/api/audit/log?take=20');
for (const i of all.j.items.filter(i => i.recordType.startsWith('importexport'))) console.log(i.recordType, '|', i.record, '|', String(i.changes).slice(0, 300));
