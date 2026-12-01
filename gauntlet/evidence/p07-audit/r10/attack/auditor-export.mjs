// Critic p07 r10: a role with audit.log.read and identity.roles.read only: what record kinds does its EXPORT of the log hold?
import { session } from './lib.mjs';
const S = await session('roles.auditor.r7@alnoor.example', 'en');
console.log('sign-in', S.status);
for (const fmt of ['csv']) {
  const r = await S.get(`/api/reports/lists/audit.log?format=${fmt}`);
  const lines = r.t.split('\n'); const kinds = {};
  for (const l of lines.slice(1)) { const k = l.split(',')[3]; if (k) kinds[k] = (kinds[k] || 0) + 1; }
  console.log(fmt, r.s, lines.length - 1, 'lines; kinds', JSON.stringify(kinds));
}
