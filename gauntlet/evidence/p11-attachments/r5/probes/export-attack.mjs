// Critic p11 r5: tenant B's full export must hold only tenant B's files; tenant A plants a canary file first.
import { Client, log } from './lib.mjs'; import fs from 'fs';
const A = new Client('A'); await A.signIn('admin@alnoor.example');
const B = new Client('B'); await B.signIn('admin@gulfsteel.example');
const canary = 'A-CANARY-' + Date.now().toString(36);
const rec = (await A.req('GET', '/api/contacts/contacts?take=1')).json.items[0].id;
const up = await A.req('POST', `/api/attachments/contacts.contacts/${rec}/files`, Buffer.from(canary), { 'X-File-Name': canary + '.txt' });
log('A canary', up.status, up.json?.id);
const st = await B.req('POST', '/api/importexport/tenant-exports', { format: 'csv' });
log('B export start', st.status, st.text.slice(0, 200));
const id = st.json?.id;
for (let i = 0; i < 120; i++) {
  const d = await B.req('POST', `/api/importexport/tenant-exports/${id}/download`);
  if (d.status === 200) { fs.writeFileSync('b-export.zip', d.buf); log('downloaded', d.buf.length); break; }
  if (d.status !== 202) { log('download', d.status, d.text.slice(0, 200)); break; }
  await new Promise(r => setTimeout(r, 5000));
}
fs.writeFileSync('canary.txt', canary + '\n' + up.json?.id);
