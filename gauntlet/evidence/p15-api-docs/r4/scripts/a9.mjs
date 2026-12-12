import { signIn, client } from '/home/shan/critic/p15-api-docs-r4/attack-lib.mjs';
import fs from 'fs';
const out = []; const log = (...a) => { const s = a.join(' '); out.push(s); console.log(s); };
const A = client(await signIn('admin@alnoor.example'));
const w = (await A('GET', '/api/integrations/webhooks?take=1')).body.items[0];
const d = (await A('GET', `/api/integrations/deliveries?take=50`)).body.items.find(x => x.deliveryStatus === 'failed' || x.deliveryStatus === 'delivered');
const t = (await A('GET', '/api/integrations/tokens?take=1')).body.items[0];
for (const who of ['viewer@alnoor.example', 'noaccess@alnoor.example']) {
  const V = client(await signIn(who));
  for (const [m, p, b] of [['GET','/api/integrations/tokens'],['GET','/api/integrations/webhooks'],['GET','/api/integrations/deliveries'],['GET','/api/integrations/tokens/permissions'],
    ['POST','/api/integrations/tokens',{tokenName:'v',permissions:['contacts.contacts.read']}],['POST',`/api/integrations/tokens/${t.id}/revoke`],
    ['POST','/api/integrations/webhooks',{webhookName:'v',url:'https://example.com/v',events:['contacts.contact.created']}],
    ['PUT',`/api/integrations/webhooks/${w.id}`,{webhookName:'v',url:'https://example.com/v',events:['contacts.contact.created'],isActive:true,version:w.version}],
    ['DELETE',`/api/integrations/webhooks/${w.id}`],['POST',`/api/integrations/webhooks/${w.id}/rotate-secret`],['POST',`/api/integrations/webhooks/${w.id}/ping`],
    ['POST',`/api/integrations/deliveries/${d.id}/replay`],['GET','/api/openapi/v1.json']]) {
    const r = await V(m, p, b); log(who, m, p.replace(/[0-9a-f-]{36}/g,'{id}'), '->', r.status, r.body?.code ?? '');
  }
}
const anon = await fetch('http://localhost:21550/api/integrations/tokens'); log('anonymous GET tokens ->', anon.status);
fs.writeFileSync('/home/shan/evidence-staging/p15-api-docs/r4/api/permission-attacks.txt', out.join('\n') + '\n');
