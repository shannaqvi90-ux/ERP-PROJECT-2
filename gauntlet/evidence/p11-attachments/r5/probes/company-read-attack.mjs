// Critic p11 r4: a user who reads companies, branches and sequences only in company X tries to read company Y's files.
import { Client, log } from './lib.mjs';
const a = new Client('admin'); await a.signIn('admin@alnoor.example');
const comps = (await a.req('GET', '/api/tenancy/companies')).json.items;
const X = comps.find(c => c.code === 'ALN-DXB'), Y = comps.find(c => c.code === 'ALN-FZE');
const tag = Date.now().toString(36);
const sw = await a.req('POST', '/api/identity/roles', { nameEn: `Critic switch ${tag}`, nameAr: `تبديل ${tag}`, permissions: ['tenancy.workplace.read', 'tenancy.workplace.switch'] });
const rd = await a.req('POST', '/api/identity/roles', { nameEn: `Critic X reader ${tag}`, nameAr: `قارئ س ${tag}`, permissions: ['tenancy.companies.read', 'tenancy.branches.read', 'numbering.sequences.read'] });
const email = `critic.xread.${tag}@alnoor.example`;
const u = await a.req('POST', '/api/identity/users', { email, displayName: `Critic X reader ${tag}`, language: 'en', password: 'Critic-Pass-2026!', mustChangePassword: false, roleIds: [sw.json.id], companyRoles: [{ roleId: rd.json.id, companyId: X.id }] });
const acc = await a.req('GET', `/api/tenancy/access/${u.json.id}`);
await a.req('PUT', `/api/tenancy/access/${u.json.id}`, { companies: comps.map(c => ({ companyId: c.id, allBranches: true, branchIds: [] })), version: acc.json?.version });
const yFiles = (await a.req('GET', `/api/attachments/tenancy.companies/${Y.id}/files`)).json.items;
log('Y company files (admin):', yFiles.map(f => f.name).join(', '));
const c = new Client('xread'); await c.signIn(email, 'Critic-Pass-2026!');
await c.req('PUT', '/api/tenancy/workplace', { companyId: X.id });
log('list Y company files', (await c.req('GET', `/api/attachments/tenancy.companies/${Y.id}/files`)).status);
for (const f of yFiles) log('content of Y file', f.name, (await c.req('GET', `/api/attachments/tenancy.companies/files/${f.id}/content`)).status);
const s = await c.req('GET', `/api/attachments/tenancy.companies/files?search=${encodeURIComponent('Trade licence')}&take=20`);
log('search Trade licence (companies):', s.status, JSON.stringify(s.json?.matches?.map(m => m.recordId)));
log('Y id in search answer:', s.text.includes(Y.id));
// audit trail of Y's company record: does it show the forged upload and delete of the earlier attack?
const h = await a.req('GET', `/api/audit/log?take=20&sort=-occurredAt`);
log('audit newest rows:', h.status, JSON.stringify((h.json?.items || []).slice(0, 8).map(i => [i.recordType, i.action, i.recordLabel, i.actorName])));
