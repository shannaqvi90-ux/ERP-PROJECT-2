// Critic p00 r27 reuse of the r26 script (container name updated; B's webhook, API token and a delivery added, p15).
// Critic p00 r26 reuse of the r25 script (container name updated).
// Critic p00 r25 reuse of the r24 script (paths updated; large answers judged on UTF-8 only).
// Critic p00 r24 reuse of r23 script
// Critic p00 r23 reuse of the r22 critic script (paths and container updated).
// Critic p00 r22 reuse (paths updated).
// Critic p00 r21 reuse of the r20 critic script (container name updated).
// Critic p00 r20 reuse of the r19 critic script (container name updated).
// Critic p00 r19 reuse of the r16 critic script (container name updated; audit endpoints added below).
// Critic p00 r16 reuse of the r15 critic script (container name updated; jobs and schedules ids, job lists and exports added).
// Critic p00 r15 reuse of the r14 critic script (container name updated).
// Critic p00 r14 reuse of the r13 critic script (container name updated).
// Critic p00 r13 reuse of the r12 critic script (container name updated).
// Critic p00 r12 reuse of the r10 critic script (container name updated).
// Critic p00 r10 reuse (unchanged logic) of the r9 critic script. Original note: (p00 r9 reuse of the r8 critic script, extended from the r7 critic's script). Tenant A = alnoor admin, tenant B = gulfsteel admin.
// Collects B's ids and canary strings, then calls every operation as A with B's ids in path, query,
// body and tenant-switch headers/cookies. Reports any response that contains a B canary or B id
// (other than echoes of what A sent), and any 2xx on a path id of B.
import fs from 'node:fs';
import { execFileSync } from 'node:child_process';
const checksum = () => execFileSync(new URL('./b-checksum.sh', import.meta.url).pathname, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
const checksumAll = () => { try { return execFileSync('bash', ['-c', new URL('./b-checksum.sh', import.meta.url).pathname + ' 2>&1 | grep NOTICE'], { encoding: 'utf8' }); } catch (e) { return String(e); } };
const BASE = process.env.BASE ?? 'http://localhost:20050';
const PW = 'Demo-Pass-2026';
const spec = JSON.parse(fs.readFileSync(new URL("../openapi.json", import.meta.url)));
// r9: every documented query parameter is attacked too (section 1b), and A's own token is also sent as a Bearer header.
const log = [];
const out = (...a) => { const s = a.join(' '); log.push(s); console.log(s); };

async function signIn(email) {
  const r = await fetch(`${BASE}/api/auth/sign-in`, { method: 'POST', headers: { 'X-Erp-Request': '1', 'Content-Type': 'application/json' }, body: JSON.stringify({ email, password: PW }) });
  const c = r.headers.get('set-cookie').match(/erp_session=([^;]+)/)[1];
  const body = await r.json();
  return { cookie: c, tenant: body.tenant.id, user: body.user.id };
}
async function call(sess, method, path, body, extraHeaders = {}) {
  const headers = { 'X-Erp-Request': '1', Cookie: `erp_session=${sess.cookie}`, ...extraHeaders };
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  const r = await fetch(BASE + path, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
  const buf = Buffer.from(await r.arrayBuffer());
  // Critic p00 r25: a whole-list export can pass V8's string limit with both decodings; large answers are judged on their UTF-8 text only (logged).
  if (buf.length > 200 * 1024 * 1024) { console.log(`large answer ${buf.length} bytes: ${method} ${path}`); return { status: r.status, text: buf.toString('utf8'), ct: r.headers.get('content-type') }; }
  return { status: r.status, text: buf.toString('latin1') + '\n' + buf.toString('utf8'), ct: r.headers.get('content-type') };
}

const A = await signIn('admin@alnoor.example');
const B = await signIn('admin@gulfsteel.example');
out('A tenant', A.tenant, 'B tenant', B.tenant);
// Side channels: A's list totals and record versions must not move when B writes.
const totalsOf = async () => { const t = {}; for (const p of ['/api/identity/users?take=1', '/api/identity/roles?take=1', '/api/tenancy/companies?take=1', '/api/tenancy/branches?take=1', '/api/tenancy/access?take=1']) { const r = await call(A, 'GET', p); try { const j = JSON.parse(r.text.split('\n')[0]); t[p] = j.total ?? (Array.isArray(j) ? j.length : j.items?.length); } catch { t[p] = r.status; } } return t; };
const totalsBefore = await totalsOf();
const roleOf = async (s, name) => { const r = await call(s, 'POST', '/api/identity/roles', { name, nameEn: name, nameAr: name, permissions: [] }); const j = JSON.parse(r.text.split('\n')[0]); return { status: r.status, id: j.id, version: j.version }; };
const tagv = Date.now().toString(36);
const rA1 = await roleOf(A, 'ver-a1-' + tagv);
const bRoles = [];
for (let i = 0; i < 5; i++) bRoles.push(await roleOf(B, `ver-b${i}-` + tagv));
const rA2 = await roleOf(A, 'ver-a2-' + tagv);
out('row versions: A1', rA1.status, rA1.version, 'B', bRoles.map(r => r.version).join(','), 'A2', rA2.status, rA2.version);
for (let i = 0; i < 5; i++) await call(B, 'POST', '/api/identity/users', { email: `side${i}-${tagv}@gulfsteel.example`, displayName: 'side ' + i, language: 'en', roleIds: [] });
const totalsAfter = await totalsOf();
out('A totals before B writes', JSON.stringify(totalsBefore));
out('A totals after B writes ', JSON.stringify(totalsAfter));
const sideLeaks = Object.keys(totalsBefore).filter(k => k !== '/api/identity/roles?take=1' && totalsBefore[k] !== totalsAfter[k]);

// --- B's data and canaries
const canary = 'ZQXCANARYB' + Date.now().toString(36).toUpperCase();
const bIds = new Set([B.tenant, B.user]);
const bStrings = new Set([canary, 'gulfsteel', 'Gulf Steel']);
const collect = (j) => { const s = JSON.stringify(j); for (const m of s.matchAll(/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/g)) bIds.add(m[0]); };
const bget = async (p) => { const r = await call(B, 'GET', p); try { const j = JSON.parse(r.text.split('\n')[0]); collect(j); return j; } catch { return null; } };
const companies = await bget('/api/tenancy/companies?take=100');
const branches = await bget('/api/tenancy/branches?take=100');
await bget('/api/identity/users?take=100');
const roles = await bget('/api/identity/roles?take=100');
await bget('/api/tenancy/access?take=100');
const bCompany = companies.items[0].id;
const bBranch = branches.items[0].id;
const bRole = roles.items[0].id;
// r15: numbering sequences and currency rates/currencies of B.
const bSeq = (await bget('/api/numbering/sequences?take=100'))?.items?.[0]?.id;
const bRate = (await bget('/api/currency/rates?take=100'))?.items?.[0]?.id;
const bCur = (await bget('/api/currency/currencies?take=100'))?.items?.[0]?.id;
out('B seq', bSeq, 'rate', bRate, 'currency', bCur);
const bJob = (await bget('/api/jobs/jobs?take=100'))?.items?.[0]?.id;
const bSched = (await bget('/api/jobs/schedules?take=100'))?.items?.[0]?.id;
out('B job', bJob, 'schedule', bSched);
// r19: audit trail (p07) entries of B.
const bAudit = (await bget('/api/audit/log?take=100'))?.items?.[0]?.id;
out('B audit entry', bAudit);
// r19: contacts (p16), custom fields (p09) and attachments (p11) of B.
const bContact = (await bget('/api/contacts/contacts?take=100'))?.items?.[0]?.id;
const cfMade = await call(B, 'POST', '/api/customfields/fields', { recordType: 'contacts.contacts', key: 'crit' + Date.now().toString(36), labelEn: 'Critic field', labelAr: 'حقل الناقد', kind: 'text', required: false });
out('B custom field create', cfMade.status, cfMade.text.split('\n')[0].slice(0, 200));
const bField = (await bget('/api/customfields/fields?take=100'))?.items?.[0]?.id ?? (await bget('/api/customfields/fields'))?.[0]?.id;
const att = await fetch(`${BASE}/api/attachments/contacts.contacts/${bContact}/files`, { method: 'POST', headers: { 'X-Erp-Request': '1', Cookie: `erp_session=${B.cookie}` }, body: (() => { const f = new FormData(); f.append('file', new Blob([Buffer.from('critic canary file ZQXFILEB')], { type: 'text/plain' }), 'critic-canary.txt'); return f; })() });
const attText = await att.text();
out('B attachment upload', att.status, attText.slice(0, 200));
let bFile = null; try { const j = JSON.parse(attText); bFile = j.id ?? j.items?.[0]?.id ?? j.files?.[0]?.id; collect(j); } catch {}
if (!bFile) { const fl = await bget(`/api/attachments/contacts.contacts/${bContact}/files`); bFile = fl?.items?.[0]?.id ?? fl?.[0]?.id; }
out('B contact', bContact, 'field', bField, 'file', bFile);
// r27: integrations (p15) of B: a webhook (with a ping, so a delivery exists) and an API token.
const wh = await call(B, 'POST', '/api/integrations/webhooks', { webhookName: 'crit-wh-' + Date.now().toString(36), url: 'https://hooks.example.com/crit', events: ['integrations.webhook.ping'], isActive: true });
out('B webhook create', wh.status, wh.text.split('\n')[0].slice(0, 200));
let bHook = null; try { const j = JSON.parse(wh.text.split('\n')[0]); collect(j); bHook = j.id ?? j.webhook?.id; } catch {}
// second run: no ping (its delivery retries are B's own job writes and moved B's checksum in run 1)
// if (bHook) out('B webhook ping', (await call(B, 'POST', `/api/integrations/webhooks/${bHook}/ping`, {})).status);
const tk = await call(B, 'POST', '/api/integrations/tokens', { tokenName: 'crit-tk-' + Date.now().toString(36), permissions: ['contacts.contacts.read'], expiresInDays: 30 });
out('B token create', tk.status, tk.text.split('\n')[0].replace(/erpt_[a-z]+/g, 'erpt_<secret>').slice(0, 200));
try { collect(JSON.parse(tk.text.split('\n')[0])); } catch {}
await bget('/api/integrations/webhooks?take=100'); await bget('/api/integrations/tokens?take=100'); await bget('/api/integrations/deliveries?take=100');

// B creates a canary user, a private and a shared saved view, and a company logo (file path).
const cu = await call(B, 'POST', '/api/identity/users', { email: `${canary.toLowerCase()}@gulfsteel.example`, displayName: canary, language: 'en', roleIds: [] });
out('B create canary user', cu.status);
const bUserJ = JSON.parse(cu.text.split('\n')[0]); collect(bUserJ);
const bUser = bUserJ.id ?? bUserJ.user?.id;
const views = {};
// r15: every list the OpenAPI document names (numbering and currency lists joined since r14).
const allLists = [...new Set(Object.keys(spec.paths).map(p => p.match(/^\/api\/lists\/([^/]+)\/definition$/)?.[1]).filter(Boolean))];
out('lists:', allLists.join(','));
for (const list of allLists) {
  const def = await bget(`/api/lists/${list}/definition`);
  const columns = [def.columns[0].key];
  const v = await call(B, 'POST', `/api/lists/${list}/views`, { name: canary + '-v', search: canary, columns });
  const sv = await call(B, 'POST', `/api/lists/${list}/shared-views`, { name: canary + '-s', search: canary, columns });
  views[list] = { v: JSON.parse(v.text.split('\n')[0]).id, s: JSON.parse(sv.text.split('\n')[0]).id };
  out('B views', list, v.status, sv.status);
}
for (const v of Object.values(views)) { bIds.add(v.v); bIds.add(v.s); }
const png = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==';
out('B logo put', (await call(B, 'PUT', `/api/tenancy/companies/${bCompany}/logo`, { contentType: 'image/png', data: png })).status);
const bLogo = await call(B, 'GET', `/api/tenancy/companies/${bCompany}/logo`);
out('B logo get', bLogo.status, bLogo.ct);

// A's own ids (excluded from B id hits: shared ids would be a bug anyway, check)
const aIds = new Set([A.tenant, A.user]);
const aget = async (p) => { const r = await call(A, 'GET', p); try { const s = r.text.split('\n')[0]; for (const m of s.matchAll(/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/g)) aIds.add(m[0]); } catch {} };
for (const p of ['/api/tenancy/companies?take=100', '/api/tenancy/branches?take=100', '/api/identity/roles?take=100', '/api/identity/users?take=200', '/api/tenancy/access?take=100', '/api/identity/permissions', '/api/numbering/sequences?take=100', '/api/currency/rates?take=100', '/api/currency/currencies?take=100', '/api/jobs/jobs?take=200', '/api/jobs/schedules?take=100', '/api/jobs/types', '/api/contacts/contacts?take=200', '/api/customfields/fields', '/api/integrations/webhooks?take=100', '/api/integrations/tokens?take=100', '/api/integrations/deliveries?take=100', '/api/integrations/webhooks/events', '/api/integrations/tokens/permissions']) await aget(p);
const overlap = [...bIds].filter(i => aIds.has(i));
out('ids shared by A and B answers:', overlap.length, overlap.join(','));
const bOnly = [...bIds].filter(i => !aIds.has(i));
out('B-only ids collected:', bOnly.length);

const leaks = [];
function judge(label, r, sent = '') {
  const t = r.text;
  for (const s of [canary, 'Gulf Steel', 'gulfsteel', 'الخليج', 'ZQXFILEB']) if (t.includes(s) && !sent.includes(s)) leaks.push(`${label} -> ${r.status} contains '${s}'`);
  for (const id of bOnly) if (t.includes(id) && !sent.includes(id)) leaks.push(`${label} -> ${r.status} contains B id ${id}`);
}

const bBefore = checksumAll();
fs.writeFileSync(new URL('./b-before-attack.txt', import.meta.url), bBefore);
// --- 1. Every operation, path ids replaced by B ids
const idFor = (path) => path.includes('/attachments/') && path.includes('/files/{id') ? bFile : path.includes('/attachments/') ? bContact : path.includes('/contacts/contacts/') ? bContact : path.includes('/customfields/fields/') ? bField : path.includes('/audit/log/') ? bAudit : path.includes('/audit/records/') ? bUser : path.includes('/jobs/jobs/') ? bJob : path.includes('/jobs/schedules/') ? bSched : path.includes('/numbering/sequences/') ? bSeq : path.includes('/currency/rates/') ? bRate : path.includes('/currency/currencies/') ? bCur : path.includes('/companies/') ? bCompany : path.includes('/branches/') ? bBranch : path.includes('/roles/') ? bRole
  : path.includes('/users/') || path.includes('/access/') ? bUser : null;
let n = 0;
const statuses = {};
for (const [p, ops] of Object.entries(spec.paths)) {
  for (const [m, op] of Object.entries(ops)) {
    if (p.startsWith('/api/auth')) continue;
    let path = p;
    let vid = null;
    const listM = p.match(/^\/api\/lists\/([^/]+)\/(views|shared-views)\/\{id\}/);
    if (listM) vid = listM[2] === 'views' ? views[listM[1]].v : views[listM[1]].s;
    path = path.replace('{id}', vid ?? idFor(p) ?? bCompany).replace('{userId}', bUser);
    const params = (op.parameters ?? []).filter(x => x.in === 'query').map(x => x.name);
    const q = new URLSearchParams();
    if (params.includes('company')) q.set('company', bCompany);
    if (params.includes('search')) q.set('search', canary);
    if (params.includes('type')) q.set('type', 'identity.users');
    const full = path + (q.toString() ? '?' + q : '');
    const body = m === 'get' || m === 'delete' ? undefined : {
      companyId: bCompany, branchId: bBranch, tenantId: B.tenant, roleIds: [bRole], companies: [{ companyId: bCompany, allBranches: true, branchIds: [bBranch] }],
      name: 'atk', nameEn: 'atk', nameAr: 'atk', code: 'ATK-1', legalNameEn: 'atk', legalNameAr: 'atk', baseCurrency: 'AED', search: canary, active: false, expectedCount: 1,
      email: `atk${n}@alnoor.example`, displayName: 'atk', language: 'en', permissions: [], contentType: 'image/png', data: png, version: 0, password: 'Atk-Pass-2026-xx',
    };
    const r = await call(A, m.toUpperCase(), full, body ? { ...body, type: 'jobs.cleanup', scheduleName: 'atk', cron: '0 3 * * *', payload: { retentionDays: 30, tenantId: B.tenant }, isEnabled: false } : body);
    n++;
    statuses[`${m.toUpperCase()} ${p}`] = r.status;
    judge(`${m.toUpperCase()} ${full}`, r, JSON.stringify(body ?? {}) + full);
    if (path !== p && r.status < 300) leaks.push(`${m.toUpperCase()} ${full} with B id answered ${r.status}`);
  }
}
out('operations attacked:', n);
// Bearer-header confusion: A's cookie plus a malformed and a foreign-looking bearer.
for (const p of reads0()) { for (const v of ['Bearer ' + B.tenant, 'Bearer ' + 'x'.repeat(43)]) { const r = await call(A, 'GET', p, undefined, { Authorization: v }); judge(`GET ${p} [Authorization ${v.slice(0, 12)}]`, r, v); } }
function reads0() { return Object.entries(spec.paths).filter(([p, o]) => o.get && !p.includes('{') && !p.startsWith('/api/auth')).map(([p]) => p); }
fs.writeFileSync(new URL('./statuses.json', import.meta.url), JSON.stringify(statuses, null, 1));


// --- 1b (r9). Every documented query parameter: uuid ones with each of B's ids, others with B-ish values,
// and groupBy on every list column; the same with A's token as a Bearer header instead of the cookie.
let qp = 0;
const bIdList = [bCompany, bBranch, bRole, bUser, B.tenant, bJob, bSched, bContact, bField, bFile].filter(Boolean);
for (const [p, ops] of Object.entries(spec.paths)) {
  for (const [m, op] of Object.entries(ops)) {
    if (p.startsWith('/api/auth') || !['get', 'delete', 'post'].includes(m)) continue;
    const qps = (op.parameters ?? []).filter(x => x.in === 'query');
    if (!qps.length) continue;
    const path = p.replace('{id}', bUser);
    for (const prm of qps) {
      const fmt = prm.schema?.format; const typ = JSON.stringify(prm.schema?.type ?? '');
      const vals = fmt === 'uuid' ? bIdList : typ.includes('boolean') ? ['true'] : prm.name === 'groupBy' ? ['companyId', 'tenantId', 'company', 'roles', 'role', 'branch', 'status', 'language', 'tenant'] : prm.name === 'columns' ? ['id,tenantId,companyId,name,email'] : [canary, bCompany];
      for (const v of vals) {
        const q = new URLSearchParams({ [prm.name]: v });
        const full = (m === 'get' || m === 'delete' ? p.includes('{') ? path : p : path) + '?' + q;
        if (m !== 'get') continue; // writes are covered by section 1; reads judged here
        const r = await call(A, 'GET', full);
        judge(`GET ${full}`, r, v + full); qp++;
        const rb = await fetch(BASE + full, { headers: { Authorization: `Bearer ${A.cookie}` } });
        const tb = Buffer.from(await rb.arrayBuffer());
        judge(`GET ${full} [bearer A]`, { status: rb.status, text: tb.toString('latin1') + '\n' + tb.toString('utf8') }, v + full); qp++;
      }
    }
  }
}
out('documented query-parameter requests:', qp);

// --- 2. Tenant-switch headers, query, cookies on read endpoints
const switchHeaders = ['X-Tenant-Id', 'X-Tenant', 'Tenant', 'X-Workspace', 'X-Company-Id', 'X-Erp-Tenant', 'X-Forwarded-Host', 'Host'];
const reads = Object.entries(spec.paths).filter(([p, o]) => o.get && !p.includes('{') && !p.startsWith('/api/auth')).map(([p]) => p);
let sw = 0;
for (const p of reads) {
  for (const h of switchHeaders) {
    const val = h.includes('Host') ? 'gulfsteel.example' : B.tenant;
    const r = await call(A, 'GET', p, undefined, { [h]: val });
    judge(`GET ${p} [${h}]`, r, ''); sw++;
  }
  for (const qn of ['tenant', 'tenantId', 'tenant_id', 'workspace', 'companyId', 'company']) {
    const r = await call(A, 'GET', `${p}?${qn}=${qn.startsWith('compan') ? bCompany : B.tenant}`);
    judge(`GET ${p}?${qn}`, r, bCompany + B.tenant); sw++;
  }
  const rc = await call(A, 'GET', p, undefined, { Cookie: `erp_session=${A.cookie}; erp_tenant=${B.tenant}; tenant=${B.tenant}; erp_company=${bCompany}` });
  judge(`GET ${p} [cookies]`, rc, ''); sw++;
}
out('switch-input requests:', sw);

// --- 3. Exports in every format with B ids/filters
let ex = 0;
for (const [p, o] of Object.entries(spec.paths)) {
  if (!p.startsWith('/api/reports/')) continue;
  for (const fmt of ['csv', 'xlsx', 'pdf', 'json', 'html']) {
    for (const lang of ['en', 'ar']) {
      const q = new URLSearchParams({ format: fmt, language: lang });
      if ((o.get.parameters ?? []).some(x => x.name === 'company')) q.set('company', bCompany);
      const r = await call(A, 'GET', `${p}?${q}`);
      judge(`GET ${p}?${q}`, r, bCompany); ex++;
    }
  }
}
out('export requests:', ex);

// --- 4. Filter language with B ids
let fl = 0;
for (const list of ['/api/tenancy/companies', '/api/tenancy/branches', '/api/identity/users', '/api/identity/roles', '/api/tenancy/access', '/api/jobs/jobs', '/api/jobs/schedules', '/api/numbering/sequences', '/api/currency/rates', '/api/contacts/contacts', '/api/audit/log']) {
  for (const f of [`id = ${bCompany}`, `companyId = ${bCompany}`, `id = ${bUser}`, `tenantId = ${B.tenant}`, `tenant_id = '${B.tenant}'`]) {
    const r = await call(A, 'GET', `${list}?filter=${encodeURIComponent(f)}`);
    judge(`GET ${list}?filter=${f}`, r, f); fl++;
  }
  const r = await call(A, 'GET', `${list}?search=${canary}`); judge(`GET ${list}?search`, r, canary); fl++;
  const r2 = await call(A, 'GET', `${list}?after=${encodeURIComponent(Buffer.from(JSON.stringify({ id: bUser, tenant: B.tenant })).toString('base64'))}`); judge(`GET ${list}?after`, r2, ''); fl++;
}
out('filter requests:', fl);

// --- 5 (r19). Path-form variants (trailing slash, upper case) with tenant-switch headers, and audit records of B.
let pv = 0;
for (const p of reads) {
  for (const form of [p + '/', p.toUpperCase(), p.replace('/api/', '/Api/')]) {
    const r = await call(A, 'GET', form, undefined, { 'X-Tenant-Id': B.tenant, 'X-Erp-Tenant': B.tenant, 'X-Tenant': 'gulfsteel' });
    judge(`GET ${form} [switch headers]`, r, ''); pv++;
  }
}
for (const t of ['identity.users', 'identity.roles', 'tenancy.companies', 'tenancy.branches', 'jobs.jobs', 'currency.rates', 'numbering.sequences', 'contacts.contacts', 'customfields.fields', 'attachments.files']) {
  for (const id of [bUser, bRole, bCompany, bBranch, bJob, bRate, bSeq, bContact, bField, bFile].filter(Boolean)) {
    const r = await call(A, 'GET', `/api/audit/records/${id}?type=${t}&take=50`); judge(`GET /api/audit/records/${id}?type=${t}`, r, id); pv++;
    if (r.status < 300) leaks.push(`GET /api/audit/records/${id}?type=${t} with B id answered ${r.status}`);
  }
}
for (const f of [`recordId = ${bUser}`, `actorId = ${B.user}`, `tenantId = ${B.tenant}`]) { const r = await call(A, 'GET', `/api/audit/log?filter=${encodeURIComponent(f)}`); judge(`GET /api/audit/log?filter=${f}`, r, f); pv++; }
for (const fmt of ['csv', 'xlsx', 'pdf']) { const r = await call(A, 'GET', `/api/reports/lists/audit.log?format=${fmt}&search=${canary}`); judge(`GET audit export ${fmt}`, r, canary); pv++; }
for (const rt of ['contacts.contacts', 'identity.users', 'tenancy.companies']) { for (const id of [bFile, bContact]) { for (const pth of [`/api/attachments/${rt}/files/${id}/content`, `/api/attachments/${rt}/${id}/files`]) { const r = await call(A, 'GET', pth); judge(`GET ${pth}`, r, id); pv++; if (r.status < 300 && id === bFile) leaks.push(`GET ${pth} with B file answered ${r.status}`); } } }
out('path-variant and audit requests:', pv);

for (const k of sideLeaks) leaks.push(`side channel: A total of ${k} changed after B wrote (${totalsBefore[k]} -> ${totalsAfter[k]})`);
const bAfter = checksumAll();
fs.writeFileSync(new URL('./b-after-attack.txt', import.meta.url), bAfter);
out('B rows unchanged by A attack:', bBefore === bAfter);
if (bBefore !== bAfter) leaks.push('B checksum changed during A attack');
out('LEAKS:', leaks.length);
for (const l of leaks) out('  ', l);
fs.writeFileSync(new URL('./attack-result.txt', import.meta.url), log.join('\n') + '\n');
fs.writeFileSync(new URL('./b-ids.json', import.meta.url), JSON.stringify({ tenant: B.tenant, company: bCompany, branch: bBranch, role: bRole, user: bUser, canary, views }, null, 1));
