export const BASE = process.env.BASE ?? "http://localhost:20350";
export class Client {
  constructor(name, ua = "CriticAgent/1.0") { this.name = name; this.cookie = ""; this.ua = ua; }
  async req(method, path, body, extra = {}) {
    const headers = { "User-Agent": this.ua, "X-Erp-Request": "1", ...extra };
    if (this.cookie) headers.Cookie = this.cookie;
    if (body !== undefined) headers["Content-Type"] = "application/json";
    const r = await fetch(BASE + path, { method, headers, body: body === undefined ? undefined : JSON.stringify(body), redirect: "manual" });
    const sc = r.headers.getSetCookie?.() ?? [];
    for (const c of sc) { const kv = c.split(";")[0]; if (kv.startsWith("erp_session=")) this.cookie = kv; }
    const text = await r.text();
    let json; try { json = JSON.parse(text); } catch { json = text; }
    return { status: r.status, json, text, headers: r.headers };
  }
  async signIn(email, password = "Demo-Pass-2026", workspace) {
    for (;;) {
      const r = await this.req("POST", "/api/auth/sign-in", { email, password, workspace });
      if (r.status === 429 && /too many|rate/i.test(r.text) && !/paused/i.test(r.text) && r.json?.code !== "auth.throttled") { await new Promise(s => setTimeout(s, 5000)); continue; }
      return r;
    }
  }
}
export const sleep = (ms) => new Promise(s => setTimeout(s, ms));
