// Critic p11 r4: a user limited to one branch of company X (role held workspace-wide) attaches a file to
// company X's own record and X's numbering sequence, rows every branch shares (ICompanyWide: such a user reads them but never changes them).
import { Client, log } from './lib.mjs';
const a = new Client('admin'); await a.signIn('admin@alnoor.example');
const comps = (await a.req('GET', '/api/tenancy/companies')).json.items;
const X = comps.find(c => c.code === 'ALN-DXB');
const br = (await a.req('GET', `/api/tenancy/branches?take=200`)).json.items.filter(b => b.companyId === X.id);
const tag = Date.now().toString(36);
const role = await a.req('POST', '/api/identity/roles', { nameEn: `Critic branch editor ${tag}`, nameAr: `محرر فرع ${tag}`, permissions: ['tenancy.workplace.read', 'tenancy.workplace.switch', 'tenancy.companies.read', 'tenancy.companies.update', 'numbering.sequences.read', 'numbering.sequences.update'] });
const email = `critic.branch.${tag}@alnoor.example`;
const u = await a.req('POST', '/api/identity/users', { email, displayName: `Critic one branch ${tag}`, language: 'en', password: 'Critic-Pass-2026!', mustChangePassword: false, roleIds: [role.json.id] });
const acc = await a.req('GET', `/api/tenancy/access/${u.json.id}`);
const put = await a.req('PUT', `/api/tenancy/access/${u.json.id}`, { companies: [{ companyId: X.id, allBranches: false, branchIds: [br[0].id] }], version: acc.json?.version });
log('role', role.status, 'user', u.status, 'access (one branch of X)', put.status, put.status >= 300 ? put.text : '');
const c = new Client('branch'); await c.signIn(email, 'Critic-Pass-2026!');
const rec = await c.req('GET', `/api/tenancy/companies/${X.id}`);
const p = await c.req('PUT', `/api/tenancy/companies/${X.id}`, { ...rec.json, cityEn: 'Changed' });
log('PUT X company record (baseline)', p.status, p.text.slice(0, 200));
const f = await c.req('POST', `/api/attachments/tenancy.companies/${X.id}/files`, Buffer.from('from a one-branch user'), { 'X-File-Name': `critic-branch-${tag}.txt` });
log('POST file to X company record', f.status, f.text.slice(0, 120));
const seq = (await a.req('GET', `/api/numbering/sequences?take=200`)).json.items.find(s => s.companyId === X.id);
const sr = await c.req('GET', `/api/numbering/sequences/${seq.id}`);
const sp = await c.req('PUT', `/api/numbering/sequences/${seq.id}`, { ...sr.json });
log('PUT X sequence (baseline)', sp.status, sp.text.slice(0, 160));
const sf = await c.req('POST', `/api/attachments/numbering.sequences/${seq.id}/files`, Buffer.from('from a one-branch user'), { 'X-File-Name': `critic-branch-${tag}.txt` });
log('POST file to X sequence', sf.status, sf.text.slice(0, 120));
