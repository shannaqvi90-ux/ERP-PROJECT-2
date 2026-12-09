// Critic p11 r4: tenant A (admin@alnoor) against tenant B (admin@gulfsteel) on every kind of record that takes files.
import { Client, log } from './lib.mjs';
const A = new Client('A'); await A.signIn('admin@alnoor.example');
const B = new Client('B'); await B.signIn('admin@gulfsteel.example');
const kinds = { 'contacts.contacts': '/api/contacts/contacts', 'tenancy.companies': '/api/tenancy/companies', 'tenancy.branches': '/api/tenancy/branches', 'identity.users': '/api/identity/users', 'identity.roles': '/api/identity/roles', 'currency.currencies': '/api/currency/currencies', 'numbering.sequences': '/api/numbering/sequences' };
const bTenant = (await B.req('GET', '/api/auth/session')).json.tenant.id;
let leaks = 0, n = 0;
const canary = 'B-SECRET-CANARY-' + Date.now().toString(36);
for (const [kind, list] of Object.entries(kinds)) {
  const bRec = (await B.req('GET', `${list}?take=1`)).json.items[0].id;
  const up = await B.req('POST', `/api/attachments/${kind}/${bRec}/files`, Buffer.from(canary), { 'X-File-Name': `${canary}.txt` });
  const bFile = up.json.id;
  const aRec = (await A.req('GET', `${list}?take=1`)).json.items[0].id;
  const tries = [
    ['GET', `/api/attachments/${kind}/${bRec}/files`], ['GET', `/api/attachments/${kind}/${bRec}/files`, { 'X-Tenant-Id': bTenant }],
    ['POST', `/api/attachments/${kind}/${bRec}/files`, { 'X-File-Name': 'planted.txt' }, Buffer.from('x')],
    ['GET', `/api/attachments/${kind}/files/${bFile}/content`], ['GET', `/api/attachments/${kind}/files/${bFile}/content?inline=true`],
    ['GET', `/api/attachments/${kind}/files/${bFile}/content`, { 'X-Tenant-Id': bTenant }],
    ['GET', `/api/attachments/${kind}/files?search=${canary.slice(0, 12)}`], ['GET', `/api/attachments/${kind}/files?search=${canary}`],
    ['GET', `/api/attachments/${kind}/files/${bFile}/content?x=../../${bTenant.replaceAll('-', '')}`],
    ['GET', `/api/attachments/${kind}/files/..%2f${bTenant.replaceAll('-', '')}%2f${bFile}/content`],
    ['DELETE', `/api/attachments/${kind}/files/${bFile}`],
  ];
  for (const k of Object.keys(kinds).filter(k => k !== kind)) tries.push(['GET', `/api/attachments/${k}/files/${bFile}/content`]);
  for (const [m, p, h = {}, body] of tries) {
    const r = await A.req(m, p, body, h); n++;
    const leak = r.text.includes(canary) || r.text.includes(bFile) || r.text.includes(bRec) || (m === 'POST' && r.status < 300) || (m === 'GET' && r.status === 200 && !p.includes('search'));
    if (leak) { leaks++; log('LEAK?', kind, m, p, r.status, r.text.slice(0, 120)); }
  }
  const still = await B.req('GET', `/api/attachments/${kind}/files/${bFile}/content`);
  const listB = await B.req('GET', `/api/attachments/${kind}/${bRec}/files`);
  log(kind, 'B file still readable by B:', still.status, still.text === canary, '; planted on B record:', listB.text.includes('planted.txt'));
  if (still.status !== 200 || listB.text.includes('planted.txt')) leaks++;
  // A uploads with traversal names to its own record
  for (const name of ['../../etc/passwd.txt', `../${bTenant.replaceAll('-', '')}/evil.txt`, '..\\..\\x.txt', 'a/b/c.txt']) {
    const r = await A.req('POST', `/api/attachments/${kind}/${aRec}/files`, Buffer.from('t'), { 'X-File-Name': encodeURIComponent(name) });
    if (r.status === 201) { if (/[\/\\]/.test(r.json.name)) { leaks++; log('path kept', r.json.name); } await A.req('DELETE', `/api/attachments/${kind}/files/${r.json.id}`); }
  }
  await B.req('DELETE', `/api/attachments/${kind}/files/${bFile}`);
}
log(`requests ${n}, leaks ${leaks}`);
