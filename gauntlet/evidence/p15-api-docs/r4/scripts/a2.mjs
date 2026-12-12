import { signIn, client } from '/home/shan/critic/p15-api-docs-r4/attack-lib.mjs';
const A = client(await signIn('admin@alnoor.example'));
const B = client(await signIn('admin@gulfsteel.example'));
const out = [];
const log = (...a) => { const s = a.join(' '); out.push(s); console.log(s); };
const bt = (await B('GET', '/api/integrations/tokens?take=50')).body.items;
const bw = (await B('GET', '/api/integrations/webhooks?take=50')).body.items;
const bd = (await B('GET', '/api/integrations/deliveries?take=50')).body.items;
log('B has', bt.length, 'tokens', bw.length, 'webhooks', bd.length, 'deliveries');
const t = bt[0].id, w = bw[0].id, d = bd.find(x => ['delivered','failed'].includes(x.deliveryStatus)).id;
const nothing = await A('GET', '/api/integrations/webhooks/00000000-0000-0000-0000-000000000001');
log('control: A GET unknown webhook id ->', nothing.status, nothing.text.slice(0,200));
const cases = [
  ['GET', `/api/integrations/tokens/${t}`], ['POST', `/api/integrations/tokens/${t}/revoke`],
  ['GET', `/api/integrations/webhooks/${w}`], ['PUT', `/api/integrations/webhooks/${w}`, { webhookName: 'pwn', url: 'https://example.com/x', events: ['contacts.contact.created'], isActive: true, version: bw[0].version }],
  ['DELETE', `/api/integrations/webhooks/${w}`], ['POST', `/api/integrations/webhooks/${w}/rotate-secret`], ['POST', `/api/integrations/webhooks/${w}/ping`],
  ['GET', `/api/integrations/deliveries/${d}`], ['POST', `/api/integrations/deliveries/${d}/replay`],
  ['GET', `/api/integrations/deliveries?filter=${encodeURIComponent(`subscriptionId eq '${w}'`)}`],
  ['GET', `/api/integrations/deliveries?search=gulfsteel`], ['GET', `/api/integrations/webhooks?search=gulfsteel`],
  ['GET', `/api/reports/lists/integrations.webhooks?format=csv&search=gulfsteel`],
  ['GET', `/api/reports/lists/integrations.deliveries?format=csv`],
  ['GET', `/api/integrations/webhooks/${w}`, undefined, { 'X-Tenant-Id': 'gulfsteel' }],
];
for (const [m, p, body, h] of cases) {
  const r = await A(m, p, body, h);
  const leak = r.text.includes('gulfsteel') || r.text.includes(w) && m !== 'GET' ;
  log('A', m, p, '->', r.status, leak ? 'LEAK?' : '', r.text.slice(0, 160).replace(/\n/g,' '));
}
// B's records unchanged?
const bw2 = (await B('GET', `/api/integrations/webhooks/${w}`)).body;
log('B webhook after attacks:', bw2.webhookName, bw2.webhookUrl, 'secretVersion', bw2.secretVersion, 'version', bw2.version, 'orig version', bw[0].version);
const bt2 = (await B('GET', `/api/integrations/tokens/${t}`)).body;
log('B token after attacks: revokedAt', bt2.revokedAt, 'state', bt2.state);
const bd2 = (await B('GET', '/api/integrations/deliveries?take=200')).body;
log('B deliveries count before', bd.length, 'after (take 200 total?)', bd2.items.length, bd2.total ?? '');
// A token used with B's tenant hints
const mk = await A('POST', '/api/integrations/tokens', { tokenName: 'critic-r4-'+Date.now(), permissions: ['integrations.webhooks.read', 'contacts.contacts.read'], expiresInDays: 1 });
log('A makes token ->', mk.status, JSON.stringify(mk.body).slice(0,200));
const sec = mk.body.token || mk.body.secret;
const T = client(sec);
for (const p of ['/api/integrations/webhooks?take=3', `/api/integrations/webhooks/${w}`, '/api/identity/users?take=1', '/api/contacts/contacts?take=1', '/api/integrations/tokens']) {
  const r = await T('GET', p); log('A-token GET', p, '->', r.status, r.text.includes('gulfsteel') ? 'LEAK' : '', r.text.slice(0,100));
}
const r2 = await T('POST', '/api/integrations/tokens', { tokenName: 'x', permissions: ['contacts.contacts.read'] }); log('token makes token ->', r2.status, r2.text.slice(0,150));
const r3 = await T('GET', '/api/integrations/webhooks?take=1', undefined, { Host: 'gulfsteel.example' }); log('A-token with Host gulfsteel ->', r3.status, r3.text.includes('gulfsteel')?'LEAK':'');
// token sent as cookie
const r4 = await fetch('http://localhost:21550/api/identity/users?take=1', { headers: { Cookie: `erp_session=${sec}`, 'X-Erp-Request': '1' } }); log('A-token as cookie on users (not granted) ->', r4.status);
// revoke and retry
const rv = await A('POST', `/api/integrations/tokens/${mk.body.id}/revoke`); log('revoke ->', rv.status);
const r5 = await T('GET', '/api/contacts/contacts?take=1'); log('after revoke ->', r5.status);
const r6 = await fetch('http://localhost:21550/api/identity/users?take=1', { headers: { Cookie: `erp_session=${sec}`, 'X-Erp-Request': '1' } }); log('after revoke as cookie ->', r6.status);
import fs from 'fs'; fs.writeFileSync('/home/shan/evidence-staging/p15-api-docs/r4/api/cross-tenant-attacks.txt', out.join('\n') + '\n');
