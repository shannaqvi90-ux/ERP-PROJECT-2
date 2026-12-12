export const BASE = process.env.BASE || 'http://localhost:21550';
export async function signIn(email, password = 'Demo-Pass-2026') {
  const r = await fetch(BASE + '/api/auth/sign-in', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Erp-Request': '1' }, body: JSON.stringify({ email, password, issueToken: true }) });
  const b = await r.json();
  if (!b.token) throw new Error('sign-in failed ' + email + ' ' + r.status + JSON.stringify(b));
  return b.token;
}
export function client(token) {
  return async (method, path, body, extra = {}) => {
    const r = await fetch(BASE + path, { method, headers: { Authorization: `Bearer ${token}`, 'X-Erp-Request': '1', 'Content-Type': 'application/json', ...extra }, body: body === undefined ? undefined : JSON.stringify(body) });
    const text = await r.text();
    let json; try { json = JSON.parse(text); } catch { json = text; }
    return { status: r.status, body: json, text };
  };
}
