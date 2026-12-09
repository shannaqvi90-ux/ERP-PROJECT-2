// Critic p00 r26: wrong passwords for one user, then the right one; hashing scheme in the database.
const BASE = 'http://localhost:20050';
const si = async (pw) => { const r = await fetch(`${BASE}/api/auth/sign-in`, { method: 'POST', headers: { 'X-Erp-Request': '1', 'Content-Type': 'application/json' }, body: JSON.stringify({ email: 'viewer@alnoor.example', password: pw }) }); return `${r.status} ${(await r.text()).slice(0, 140)}`; };
for (let i = 1; i <= 7; i++) console.log('wrong', i, await si('Wrong-Pass-' + i));
console.log('right password after the wrong ones:', await si('Demo-Pass-2026'));
