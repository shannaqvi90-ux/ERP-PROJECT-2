import { signIn, client } from '/home/shan/critic/p15-api-docs-r4/attack-lib.mjs';
const A = client(await signIn('admin@alnoor.example'));
const B = client(await signIn('admin@gulfsteel.example'));
for (const [n, c] of [['A', A], ['B', B]]) {
  for (const p of ['/api/integrations/tokens?take=5', '/api/integrations/webhooks?take=5', '/api/integrations/deliveries?take=5', '/api/integrations/webhooks/events']) {
    const r = await c('GET', p); console.log(n, p, r.status, JSON.stringify(r.body).slice(0, 400));
  }
}
