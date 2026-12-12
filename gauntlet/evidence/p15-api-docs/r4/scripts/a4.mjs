import { signIn, client } from '/home/shan/critic/p15-api-docs-r4/attack-lib.mjs';
import fs from 'fs';
const A = client(await signIn('admin@alnoor.example'));
const B = client(await signIn('admin@gulfsteel.example'));
const out = []; const log = (...a) => { const s = a.join(' '); out.push(s); console.log(s); };
const tag = Date.now().toString(36);
const wa = await A('POST', '/api/integrations/webhooks', { webhookName: 'critic A ' + tag, url: `https://example.com/critic-a-${tag}`, events: ['contacts.contact.created'], isActive: true });
const wb = await B('POST', '/api/integrations/webhooks', { webhookName: 'critic B ' + tag, url: `https://example.com/critic-b-${tag}`, events: ['contacts.contact.created'], isActive: true });
log('A webhook', wa.status, wa.body.id, 'secret shown:', !!wa.body.secret, Object.keys(wa.body).join(','));
log('B webhook', wb.status, wb.body.id);
const c = await A('POST', '/api/contacts/contacts', { kind: 'organisation', nameEn: 'Critic Hook Co ' + tag, nameAr: 'شركة الناقد ' + tag, country: 'AE', emirate: 'dubai', defaultCurrency: 'AED' });
log('A contact', c.status, c.body.id ?? JSON.stringify(c.body).slice(0,300));
await new Promise(r => setTimeout(r, 15000));
const da = (await A('GET', `/api/integrations/deliveries?take=20&filter=${encodeURIComponent(`subscriptionId eq '${wa.body.id}'`)}`));
log('A deliveries for its webhook', da.status, JSON.stringify(da.body).slice(0, 600));
const all = (await B('GET', `/api/integrations/deliveries?take=200`)).body.items;
const bHits = all.filter(x => x.subscriptionId === wb.body.id);
log('B deliveries to its webhook (expect 0):', bHits.length, 'B total', all.length);
if (da.body.items?.[0]) {
  const det = await A('GET', `/api/integrations/deliveries/${da.body.items[0].id}`);
  log('A delivery detail', det.status, JSON.stringify(det.body).slice(0, 1500));
  const det2 = await B('GET', `/api/integrations/deliveries/${da.body.items[0].id}`);
  log('B reads A delivery ->', det2.status);
}
fs.writeFileSync('/home/shan/evidence-staging/p15-api-docs/r4/api/webhook-isolation.txt', out.join('\n') + '\n');
fs.writeFileSync('/tmp/claude-1000/-home-shan-ERP-PROJECT-2/05653939-cfaa-424f-8082-bbd46d0114d5/scratchpad/hooks.json', JSON.stringify({ wa: wa.body.id, wb: wb.body.id, contact: c.body.id, tag }));
