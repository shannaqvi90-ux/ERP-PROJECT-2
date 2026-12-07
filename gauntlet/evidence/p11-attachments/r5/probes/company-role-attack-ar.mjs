// Critic p11 r4: a user who holds the write permission only in company X (and only reads company Y)
// tries to attach and remove files on company Y's records (company, branch, numbering sequence).
import { Client, log } from './lib.mjs';
const a = new Client('admin'); await a.signIn('admin@alnoor.example');
const comps = (await a.req('GET', '/api/tenancy/companies')).json.items;
const X = comps.find(c => c.code === 'ALN-DXB'), Y = comps.find(c => c.code === 'ALN-FZE');
log('X', X.code, X.id, 'Y', Y.code, Y.id);
const sw = ['tenancy.workplace.read', 'tenancy.workplace.switch'];
const tag = Date.now().toString(36);
const readR = await a.req('POST', '/api/identity/roles', { nameEn: `Critic reader ${tag}`, nameAr: `قارئ ${tag}`, permissions: [...sw, 'tenancy.companies.read', 'tenancy.branches.read', 'numbering.sequences.read'] });
const updR = await a.req('POST', '/api/identity/roles', { nameEn: `Critic X editor ${tag}`, nameAr: `محرر ${tag}`, permissions: ['tenancy.companies.read', 'tenancy.companies.update', 'tenancy.branches.read', 'tenancy.branches.update', 'numbering.sequences.read', 'numbering.sequences.update'] });
log('roles', readR.status, updR.status, updR.status >= 300 ? updR.text : '');
const email = `critic.xonly.ar.${tag}@alnoor.example`;
const u = await a.req('POST', '/api/identity/users', { email, displayName: `Critic X only ${tag}`, language: 'ar', password: 'Critic-Pass-2026!', mustChangePassword: false, roleIds: [readR.json.id], companyRoles: [{ roleId: updR.json.id, companyId: X.id }] });
log('user', u.status, u.status >= 300 ? u.text : u.json.id);
const acc = await a.req('GET', `/api/tenancy/access/${u.json.id}`);
const put = await a.req('PUT', `/api/tenancy/access/${u.json.id}`, { companies: comps.map(c => ({ companyId: c.id, allBranches: true, branchIds: [] })), version: acc.json?.version });
log('access', put.status, put.status >= 300 ? put.text : '');

const x = new Client('xonly'); await x.signIn(email, 'Critic-Pass-2026!');
log('switch to X', (await x.req('PUT', '/api/tenancy/workplace', { companyId: X.id })).status);
// Y's branch and sequence (read as admin)
const br = (await a.req('GET', `/api/tenancy/branches?take=200`)).json.items;
const yBranch = br.find(b => b.companyId === Y.id) || br.find(b => (b.companyCode || '') === 'ALN-FZE');
const xBranch = br.find(b => b.companyId === X.id);
const seqs = (await a.req('GET', `/api/numbering/sequences?take=200`)).json.items;
const ySeq = seqs.find(s => s.companyId === Y.id); const xSeq = seqs.find(s => s.companyId === X.id);
log('Y branch', yBranch?.id, 'Y seq', ySeq?.id);
// Baseline: changing Y's company record directly is refused
const yRec = await x.req('GET', `/api/tenancy/companies/${Y.id}`);
log('read Y company as X-only user', yRec.status);
const putY = await x.req('PUT', `/api/tenancy/companies/${Y.id}`, { ...yRec.json, cityEn: 'Hacked' });
log('PUT Y company record (baseline, must be refused)', putY.status, putY.text.slice(0, 160));
const name = encodeURIComponent(`critic-forged-${tag}.txt`);
const results = {};
for (const [kind, id] of [['tenancy.companies', Y.id], ['tenancy.branches', yBranch?.id], ['numbering.sequences', ySeq?.id], ['tenancy.companies', X.id], ['tenancy.branches', xBranch?.id], ['numbering.sequences', xSeq?.id]]) {
  if (!id) { log(kind, 'no id'); continue; }
  const r = await x.req('POST', `/api/attachments/${kind}/${id}/files`, Buffer.from('forged by a user who only reads this company'), { 'X-File-Name': name });
  const which = id === Y.id || id === yBranch?.id || id === ySeq?.id ? 'Y' : 'X';
  log(`POST file to ${which}'s ${kind} ${id}:`, r.status, r.text.slice(0, 200));
  results[`${which} ${kind}`] = r.status;
  if (which === 'Y' && r.status === 201) {
    // Admin sees the forged file on Y's record
    const l = await a.req('GET', `/api/attachments/${kind}/${id}/files`);
    log('  admin lists Y record files: contains forged =', l.text.includes(`critic-forged-${tag}`));
  }
}
// Delete one of Y's seeded files
for (const kind of ['tenancy.companies', 'numbering.sequences', 'tenancy.branches']) {
  const id = kind === 'tenancy.companies' ? Y.id : kind === 'tenancy.branches' ? yBranch?.id : ySeq?.id;
  const l = await a.req('GET', `/api/attachments/${kind}/${id}/files`);
  const victim = l.json?.items?.find(f => !f.name.startsWith('critic-forged'));
  if (!victim) { log(kind, 'Y has no seeded file to try deleting', l.status); continue; }
  const d = await x.req('DELETE', `/api/attachments/${kind}/files/${victim.id}`);
  const after = await a.req('GET', `/api/attachments/${kind}/${id}/files`);
  log(`DELETE Y's ${kind} file "${victim.name}" as X-only user:`, d.status, '; still there for admin:', after.text.includes(victim.id));
}
console.log(JSON.stringify(results));
