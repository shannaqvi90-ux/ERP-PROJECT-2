import { signIn, client } from '/home/shan/critic/p15-api-docs-r4/attack-lib.mjs';
const A = client(await signIn('admin@alnoor.example'));
const r = await A('GET', `/api/audit/log?take=6&filter=${encodeURIComponent("recordType eq 'integrations.webhook_delivery_log'")}`);
for (const x of r.body.items) console.log(x.occurredAt, x.actorKind, x.actorName, x.action, x.changes?.slice(0,160));
