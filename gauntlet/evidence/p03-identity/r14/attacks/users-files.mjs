// Critic p03 r14: files on users (identity.users records). B attaches a canary file to its own user; A (admin of another workspace)
// tries to list, read, find through the palette search and delete it by B's ids; a B reader without users.read is refused.
import { session } from '../walks/api.mjs';
const out = []; const log = (s) => { out.push(s); console.log(s); };
const A = await session('admin@alnoor.example'), B = await session('admin@gulfsteel.example');
const canary = 'zzfile' + Date.now().toString(36);
const uB = (await B.call('GET', '/api/identity/users?take=1')).j.items[0];
const up = await B.call('POST', `/api/attachments/identity.users/${uB.id}/files`, { file: `${canary}.txt`, data: Buffer.from(`canary ${canary}`).toString('base64') });
log(`B upload ${up.s} ${up.t.slice(0, 160)}`);
const fid = up.j?.id;
const listB = await B.call('GET', `/api/attachments/identity.users/${uB.id}/files`);
log(`B list own ${listB.s} has canary: ${listB.t.includes(canary)}`);
for (const [m, p] of [['GET', `/api/attachments/identity.users/${uB.id}/files`], ['GET', `/api/attachments/identity.users/files/${fid}/content`], ['GET', `/api/attachments/identity.users/files?search=${canary}`], ['GET', `/api/attachments/identity.users/files?q=${canary}`], ['GET', `/api/attachments/contacts.contacts/files/${fid}/content`], ['DELETE', `/api/attachments/identity.users/files/${fid}`], ['POST', `/api/attachments/identity.users/${uB.id}/files`]]) {
  const r = await A.call(m, p, m === 'POST' ? { file: 'evil.txt', data: Buffer.from('evil').toString('base64') } : undefined);
  log(`A ${m} ${p} -> ${r.s} leaks canary: ${r.t.includes(canary)} ${r.t.slice(0, 120)}`);
}
const after = await B.call('GET', `/api/attachments/identity.users/${uB.id}/files`);
log(`B list after A's attempts ${after.s} canary still there: ${after.t.includes(canary)}; evil file: ${after.t.includes('evil.txt')}`);
const content = await B.call('GET', `/api/attachments/identity.users/files/${fid}/content`);
log(`B reads own content ${content.s} ${content.t.slice(0, 60)}`);
(await import('node:fs')).writeFileSync(new URL('./users-files.txt', import.meta.url), out.join('\n') + '\n');
