import { signIn, client } from '/home/shan/critic/p15-api-docs-r4/attack-lib.mjs';
import fs from 'fs';
const h = JSON.parse(fs.readFileSync('hooks.json'));
const A = client(await signIn('admin@alnoor.example')); const B = client(await signIn('admin@gulfsteel.example'));
for (const [c, id] of [[A, h.wa], [B, h.wb]]) { const r = await c('DELETE', `/api/integrations/webhooks/${id}`); console.log('delete', id, r.status); }
for (const c of [A, B]) { const l = (await c('GET', '/api/integrations/webhooks?take=50&search=critic')).body.items; for (const w of l) { const r = await c('DELETE', `/api/integrations/webhooks/${w.id}`); console.log('delete', w.webhookName, r.status); } }
