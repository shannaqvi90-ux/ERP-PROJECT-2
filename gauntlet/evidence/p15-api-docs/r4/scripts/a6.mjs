import { signIn, client } from '/home/shan/critic/p15-api-docs-r4/attack-lib.mjs';
const A = client(await signIn('admin@alnoor.example'));
const e = await A('GET', '/api/integrations/webhooks/events'); console.log(e.body.map(x => x.key).join('\n'));
const Ar = client(await signIn('admin.ar@alnoor.example'));
const e2 = await Ar('GET', '/api/integrations/webhooks/events', undefined, {'Accept-Language':'ar'}); console.log(e2.body.map(x => x.label).join(' | '));
