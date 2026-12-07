import { BASE } from './lib.mjs';
export async function session(email, password = 'Demo-Pass-2026') {
  const r = await fetch(BASE + '/api/auth/sign-in', { method: 'POST', headers: { 'content-type': 'application/json', 'X-Erp-Request': '1' }, body: JSON.stringify({ email, password, issueToken: true }) });
  const j = await r.json(); if (!j.token) throw new Error('sign-in ' + email + ' ' + r.status + JSON.stringify(j));
  const call = async (m, p, body) => { const x = await fetch(BASE + p, { method: m, headers: { authorization: 'Bearer ' + j.token, 'X-Erp-Request': '1', ...(body !== undefined ? { 'content-type': 'application/json' } : {}) }, body: body !== undefined ? JSON.stringify(body) : undefined }); const t = await x.text(); let js = null; try { js = JSON.parse(t); } catch {} return { s: x.status, t, j: js }; };
  return { ...j, call };
}
