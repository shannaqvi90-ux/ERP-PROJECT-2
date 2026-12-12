// Critic p00 r26: which rows of A's audit-log CSV carry tenant B's id.
const BASE = 'http://localhost:20050', PW = 'Demo-Pass-2026';
const r0 = await fetch(`${BASE}/api/auth/sign-in`, { method: 'POST', headers: { 'X-Erp-Request': '1', 'Content-Type': 'application/json' }, body: JSON.stringify({ email: 'admin@alnoor.example', password: PW }) });
const A = r0.headers.get('set-cookie').match(/erp_session=([^;]+)/)[1];
const r = await fetch(`${BASE}/api/reports/lists/audit.log?format=csv&language=en`, { headers: { 'X-Erp-Request': '1', Cookie: `erp_session=${A}` } });
const t = await r.text();
const lines = t.split('\n');
console.log('header:', lines[0].slice(0, 300));
for (const l of lines.filter(l => l.includes('0190a000-0000-7000-8000-000000000002')).slice(0, 5)) console.log('ROW:', l.slice(0, 600));
