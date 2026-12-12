import { signIn, client } from '/home/shan/critic/p15-api-docs-r4/attack-lib.mjs';
import fs from 'fs';
const A = client(await signIn('admin@alnoor.example'));
const r = await A('GET', `/api/audit/log?take=15&filter=${encodeURIComponent("recordType eq 'integrations.webhook_subscriptions'")}`);
console.log(r.status, JSON.stringify(r.body).slice(0, 1500));
const r2 = await A('GET', `/api/audit/log?take=5&search=critic`);
console.log(r2.status, JSON.stringify(r2.body).slice(0, 1500));
fs.writeFileSync('/home/shan/evidence-staging/p15-api-docs/r4/api/audit.txt', JSON.stringify([r.body, r2.body], null, 1));
