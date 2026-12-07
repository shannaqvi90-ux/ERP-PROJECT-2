// Small API helper for the critic's attacks (critic-written, not product code).
export const BASE = process.env.BASE ?? "http://localhost:21750";

export async function signIn(email, password = "Demo-Pass-2026") {
  const r = await fetch(`${BASE}/api/auth/sign-in`, {
    method: "POST",
    headers: { "content-type": "application/json", "X-Erp-Request": "1" },
    body: JSON.stringify({ email, password, issueToken: true }),
  });
  const body = await r.json().catch(() => ({}));
  if (!r.ok) throw new Error(`sign-in ${email}: ${r.status} ${JSON.stringify(body)}`);
  const token = body.token ?? body.accessToken ?? body.bearer;
  if (!token) throw new Error(`no token in ${JSON.stringify(body).slice(0, 300)}`);
  return token;
}

export async function call(token, method, path, json, headers = {}) {
  const r = await fetch(`${BASE}${path}`, {
    method,
    headers: {
      authorization: `Bearer ${token}`,
      "X-Erp-Request": "1",
      ...(json !== undefined ? { "content-type": "application/json" } : {}),
      ...headers,
    },
    body: json !== undefined ? JSON.stringify(json) : undefined,
  });
  const text = await r.text();
  return { status: r.status, text, ct: r.headers.get("content-type") };
}
