import { Client, log } from './lib.mjs';
const a = new Client('admin'); await a.signIn('admin@alnoor.example');
const user = (await a.req('GET', '/api/identity/users?take=1')).json.items[0].id;
const tiff = Buffer.concat([Buffer.from([0x49, 0x49, 0x2a, 0x00, 8, 0, 0, 0]), Buffer.alloc(64)]);
const heic = Buffer.concat([Buffer.from([0, 0, 0, 0x18]), Buffer.from('ftypheic'), Buffer.alloc(64)]);
const png = Buffer.from('89504e470d0a1a0a0000000d49484452000000010000000108060000001f15c4890000000d49444154789c6360000002000100e221bc330000000049454e44ae426082', 'hex');
for (const [name, body] of [['scan.tiff', tiff], ['scan.tif', tiff], ['phone.heic', heic], ['fake.pdf', Buffer.from('MZ not a pdf')], ['photo.png', png], ['big.txt', Buffer.alloc(21 * 1024 * 1024, 0x41)], ['empty.txt', Buffer.alloc(0)], ['run.exe', Buffer.from('MZ')]]) {
  const r = await a.req('POST', `/api/attachments/identity.users/${user}/files`, body, { 'X-File-Name': name });
  log(name, r.status, (r.json?.title || r.json?.name || '').slice(0, 90));
  if (r.status === 201) {
    const c = await a.req('GET', `/api/attachments/identity.users/files/${r.json.id}/content?inline=true`);
    log('  inline content', c.status, c.headers.get('content-type'), c.headers.get('content-disposition'), c.headers.get('content-security-policy'));
    await a.req('DELETE', `/api/attachments/identity.users/files/${r.json.id}`);
  }
}
