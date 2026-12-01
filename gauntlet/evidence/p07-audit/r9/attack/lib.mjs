export const BASE = process.env.BASE || 'http://localhost:20750';
export const PW = 'Demo-Pass-2026';
export async function session(email, lang) {
  const r = await fetch(BASE + '/api/auth/sign-in', { method: 'POST', headers: { 'content-type': 'application/json', 'X-Erp-Request': '1' }, body: JSON.stringify({ email, password: PW, issueToken: true }) });
  const body = await r.json().catch(() => ({}));
  const h = { 'X-Erp-Request': '1', 'content-type': 'application/json' };
  if (body.token) h.authorization = 'Bearer ' + body.token;
  if (lang) h['accept-language'] = lang;
  const call = async (m, p, b, extra = {}) => { const x = await fetch(BASE + p, { method: m, headers: { ...h, ...extra }, body: b === undefined ? undefined : JSON.stringify(b) }); const t = await x.text(); let j = null; try { j = JSON.parse(t); } catch {} return { s: x.status, t, j, x }; };
  return { status: r.status, h, get: (p, e) => call('GET', p, undefined, e), post: (p, b) => call('POST', p, b), put: (p, b) => call('PUT', p, b), del: p => call('DELETE', p) };
}
