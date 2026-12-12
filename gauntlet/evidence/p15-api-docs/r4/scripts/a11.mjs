import { signIn, BASE } from '/home/shan/critic/p15-api-docs-r4/attack-lib.mjs';
import fs from 'fs';
const tok = await signIn('admin.ar@alnoor.example');
for (const [list, fmt] of [['integrations.deliveries','csv'],['integrations.deliveries','pdf'],['integrations.tokens','csv'],['integrations.webhooks','xlsx']]) {
  const r = await fetch(`${BASE}/api/reports/lists/${list}?format=${fmt}&take=20`, { headers: { Authorization: `Bearer ${tok}`, 'Accept-Language': 'ar' } });
  const buf = Buffer.from(await r.arrayBuffer());
  fs.writeFileSync(`/home/shan/evidence-staging/p15-api-docs/r4/api/${list}-ar.${fmt}`, buf);
  console.log(list, fmt, r.status, r.headers.get('content-type'), buf.length, fmt === 'csv' ? buf.toString('utf8').split('\n').slice(0,3).join(' // ') : '');
}
