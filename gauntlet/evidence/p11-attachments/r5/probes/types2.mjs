import { Client, log } from './lib.mjs';
const a = new Client('admin'); await a.signIn('admin@alnoor.example');
const rec = (await a.req('GET', '/api/contacts/contacts?take=1')).json.items[0].id;
const zip = Buffer.from('504b0304140000000000', 'hex');
for (const [name, body] of [['x.svg', Buffer.from('<svg xmlns="http://www.w3.org/2000/svg" onload="alert(1)"/>')], ['x.html', Buffer.from('<script>alert(1)</script>')], ['x.txt', Buffer.from('<html><script>alert(1)</script></html>')], ['x.csv', Buffer.from('a,b\n1,2\n')], ['x.xlsx', zip], ['x.docx', zip], ['فاتورة ضريبية.pdf', Buffer.from('%PDF-1.4\n%%EOF')], ['x.PDF', Buffer.from('%PDF-1.4\n%%EOF')], ['x.eml', Buffer.from('From: a')], ['x.msg', Buffer.from([0xd0,0xcf,0x11,0xe0,0xa1,0xb1,0x1a,0xe1])], ['x.zip', zip]]) {
  const r = await a.req('POST', `/api/attachments/contacts.contacts/${rec}/files`, body, { 'X-File-Name': encodeURIComponent(name) });
  log(name, r.status, (r.json?.title || r.json?.name || '').slice(0, 80), r.json?.contentType || '');
  if (r.status === 201) {
    const c = await a.req('GET', `/api/attachments/contacts.contacts/files/${r.json.id}/content?inline=true`);
    log('  inline', c.status, c.headers.get('content-type'), c.headers.get('content-disposition'), c.headers.get('x-content-type-options'));
    await a.req('DELETE', `/api/attachments/contacts.contacts/files/${r.json.id}`);
  }
}
// JSON upload with traversal name, and JSON upload without permission (viewer)
const j = await a.req('POST', `/api/attachments/contacts.contacts/${rec}/files`, { file: '../../../x.txt', data: Buffer.from('hi').toString('base64') });
log('json traversal', j.status, j.json?.name); if (j.status === 201) await a.req('DELETE', `/api/attachments/contacts.contacts/files/${j.json.id}`);
const v = new (await import('./lib.mjs')).Client('viewer'); await v.signIn('viewer@alnoor.example');
const vl = await v.req('GET', `/api/attachments/contacts.contacts/${rec}/files`);
log('viewer list', vl.status, 'canChange', vl.json?.canChange);
const vp = await v.req('POST', `/api/attachments/contacts.contacts/${rec}/files`, Buffer.from('x'), { 'X-File-Name': 'v.txt' });
log('viewer upload', vp.status);
if (vl.json?.items?.[0]) { const vd = await v.req('DELETE', `/api/attachments/contacts.contacts/files/${vl.json.items[0].id}`); log('viewer delete', vd.status); }
const n = new (await import('./lib.mjs')).Client('noaccess'); await n.signIn('noaccess@alnoor.example');
log('noaccess list', (await n.req('GET', `/api/attachments/contacts.contacts/${rec}/files`)).status);
if (vl.json?.items?.[0]) log('noaccess content', (await n.req('GET', `/api/attachments/contacts.contacts/files/${vl.json.items[0].id}/content`)).status);
const anon = new (await import('./lib.mjs')).Client('anon');
if (vl.json?.items?.[0]) log('anonymous content', (await anon.req('GET', `/api/attachments/contacts.contacts/files/${vl.json.items[0].id}/content`)).status);
// Max files per record
const lst = await a.req('GET', `/api/attachments/contacts.contacts/${rec}/files`);
log('limits', lst.json.maxFiles, lst.json.maxFileBytes, lst.json.extensions.join(','));
