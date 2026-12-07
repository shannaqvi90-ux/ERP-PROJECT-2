// Critic p11 r5: file writes on records whose own module refuses the change beyond the kernel's company rules:
// a user manager (identity.users.read+update only) on the administrator's user record (PUT refused: userBeyondOwn),
// and a role editor on a system role (PUT refused: systemRole) and on a role granting more than the editor holds (roleBeyondOwn).
import { Client, log } from './lib.mjs';
const a = new Client('admin'); await a.signIn('admin@alnoor.example');
const tag = Date.now().toString(36);
const role = await a.req('POST', '/api/identity/roles', { nameEn: `Critic HR clerk ${tag}`, nameAr: `موظف ${tag}`, permissions: ['identity.users.read', 'identity.users.update', 'identity.roles.read', 'identity.roles.update'] });
log('role', role.status, role.status >= 300 ? role.text : '');
const email = `critic.hr.${tag}@alnoor.example`;
const u = await a.req('POST', '/api/identity/users', { email, displayName: `Critic HR clerk ${tag}`, language: 'en', password: 'Critic-Pass-2026!', mustChangePassword: false, roleIds: [role.json.id] });
log('user', u.status, u.status >= 300 ? u.text : u.json.id);
const comps = (await a.req('GET', '/api/tenancy/companies')).json.items;
const acc = await a.req('GET', `/api/tenancy/access/${u.json.id}`);
const put = await a.req('PUT', `/api/tenancy/access/${u.json.id}`, { companies: comps.map(c => ({ companyId: c.id, allBranches: true, branchIds: [] })), version: acc.json?.version });
log('access every company', put.status);
const c = new Client('hr'); await c.signIn(email, 'Critic-Pass-2026!');
const adminId = (await a.req('GET', '/api/auth/session')).json.user?.id ?? (await a.req('GET', '/api/auth/session')).json.userId;
log('admin id', adminId);
const adm = await c.req('GET', `/api/identity/users/${adminId}`);
const pu = await c.req('PUT', `/api/identity/users/${adminId}`, { ...adm.json, displayName: adm.json.displayName + ' x' });
log('PUT admin user as clerk (baseline)', pu.status, pu.text.slice(0, 160));
// admin attaches a passport copy to own record; the clerk tries to delete it and to add one
const up = await a.req('POST', `/api/attachments/identity.users/${adminId}/files`, Buffer.from('passport copy of the administrator'), { 'X-File-Name': `passport-${tag}.txt` });
log('admin uploads own passport copy', up.status);
const l = await c.req('GET', `/api/attachments/identity.users/${adminId}/files`);
log('clerk lists admin files: canChange =', l.json?.canChange, 'count', l.json?.total);
const add = await c.req('POST', `/api/attachments/identity.users/${adminId}/files`, Buffer.from('forged by clerk'), { 'X-File-Name': `forged-${tag}.txt` });
log('clerk POST file to admin user', add.status, add.text.slice(0, 140));
const del = await c.req('DELETE', `/api/attachments/identity.users/files/${up.json.id}`);
const after = await a.req('GET', `/api/attachments/identity.users/${adminId}/files`);
log('clerk DELETE admin passport copy', del.status, '; still there:', after.text.includes(up.json.id));
// roles
const roles = (await a.req('GET', '/api/identity/roles?take=100')).json.items;
const sys = roles.find(r => r.isSystem) || roles.find(r => /admin/i.test(r.nameEn));
log('system role', sys?.nameEn, sys?.isSystem);
const sr = await c.req('GET', `/api/identity/roles/${sys.id}`);
const sp = await c.req('PUT', `/api/identity/roles/${sys.id}`, { ...sr.json, nameEn: sr.json.nameEn });
log('PUT system role as clerk (baseline)', sp.status, sp.text.slice(0, 120));
const sf = await c.req('POST', `/api/attachments/identity.roles/${sys.id}/files`, Buffer.from('forged'), { 'X-File-Name': `forged-${tag}.txt` });
log('clerk POST file to system role', sf.status, sf.text.slice(0, 100));
const other = roles.find(r => !r.isSystem && r.id !== role.json.id && !r.nameEn.startsWith('Critic'));
const or = await c.req('GET', `/api/identity/roles/${other.id}`);
const op = await c.req('PUT', `/api/identity/roles/${other.id}`, { ...or.json });
log(`PUT role "${other.nameEn}" as clerk (baseline)`, op.status, op.text.slice(0, 120));
const ou = await a.req('POST', `/api/attachments/identity.roles/${other.id}/files`, Buffer.from('approval memo'), { 'X-File-Name': `memo-${tag}.txt` });
const od = await c.req('DELETE', `/api/attachments/identity.roles/files/${ou.json.id}`);
log(`clerk DELETE admin's file on role "${other.nameEn}"`, od.status);
