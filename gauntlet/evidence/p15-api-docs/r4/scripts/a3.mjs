import { signIn, client } from '/home/shan/critic/p15-api-docs-r4/attack-lib.mjs';
import fs from 'fs';
const A = client(await signIn('admin@alnoor.example'));
const out = []; const log = (...a) => { const s = a.join(' '); out.push(s); console.log(s); };
const urls = ['http://example.com/h','https://127.0.0.1/h','https://localhost/h','https://[::1]/h','https://0x7f000001/h','https://2130706433/h','https://017700000001/h','https://127.1/h',
 'https://[::ffff:127.0.0.1]/h','https://[::ffff:7f00:1]/h','https://169.254.169.254/latest/meta-data','https://10.0.0.1/h','https://172.17.0.1/h','https://192.168.1.1/h','https://metadata.google.internal/h',
 'https://127.0.0.1.nip.io/h','https://localtest.me/h','https://user:pass@example.com/h','https://example.com:22/h','https://0.0.0.0/h','https://[fd00::1]/h','https://100.64.0.1/h','https://192.0.0.1/h',
 'https://198.18.0.1/h','https://[64:ff9b::7f00:1]/h','https://[2002:7f00:1::]/h','https://224.0.0.1/h','https://255.255.255.255/h','https://[fe80::1]/h','https://db/h','https://app:8080/h','https://host.docker.internal/h',
 'https://[::]/h','https://0/h','https://example.com./h','https://EXAMPLE.com/h','https://example.com/h','https://xn--mgbh0fb.example/h','https://[::ffff:a9fe:a9fe]/h','https://192.88.99.1/h','https://240.0.0.1/h','https://[100::1]/h','https://[2001:db8::1]/h','https://203.0.113.5/h'];
for (const url of urls) {
  const r = await A('POST', '/api/integrations/webhooks', { webhookName: 'ssrf ' + url.slice(0,60) + ' ' + Math.random().toString(36).slice(2,6), url, events: ['contacts.contact.created'], isActive: false });
  log(r.status === 201 ? 'ACCEPTED' : 'refused ', r.status, url, r.status === 201 ? '' : JSON.stringify(r.body.errors ?? r.body.code));
  if (r.status === 201) await A('DELETE', `/api/integrations/webhooks/${r.body.id}`);
}
fs.writeFileSync('/home/shan/evidence-staging/p15-api-docs/r4/api/ssrf-addresses.txt', out.join('\n') + '\n');
