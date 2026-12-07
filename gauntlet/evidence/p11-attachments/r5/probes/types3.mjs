import { Client, log } from './lib.mjs'; import fs from 'fs';
const a = new Client('admin'); await a.signIn('admin@alnoor.example');
const rec = (await a.req('GET', '/api/contacts/contacts?take=1')).json.items[0].id;
for (const n of ['real.xlsx', 'real.docx', 'real.zip']) {
  const r = await a.req('POST', `/api/attachments/contacts.contacts/${rec}/files`, fs.readFileSync(n), { 'X-File-Name': n });
  log(n, r.status, r.json?.title || r.json?.contentType); if (r.status === 201) await a.req('DELETE', `/api/attachments/contacts.contacts/files/${r.json.id}`);
}
