export const BASE = process.env.BASE || 'http://localhost:21170';
export const PW = 'Demo-Pass-2026';
export class Client {
  constructor(name) { this.name = name; this.cookies = {}; }
  hdrs(extra = {}) {
    const c = Object.entries(this.cookies).map(([k, v]) => `${k}=${v}`).join('; ');
    return { ...(c ? { cookie: c } : {}), 'X-Erp-Request': '1', ...extra };
  }
  keep(res) {
    for (const sc of res.headers.getSetCookie?.() || []) { const [kv] = sc.split(';'); const i = kv.indexOf('='); this.cookies[kv.slice(0, i)] = kv.slice(i + 1); }
  }
  async req(method, path, body, headers = {}) {
    const opts = { method, headers: this.hdrs(headers) };
    if (body instanceof Uint8Array || Buffer.isBuffer(body)) { opts.body = body; opts.headers['content-type'] = opts.headers['content-type'] || 'application/octet-stream'; }
    else if (body !== undefined) { opts.body = JSON.stringify(body); opts.headers['content-type'] = 'application/json'; }
    const res = await fetch(BASE + path, opts); this.keep(res);
    const buf = Buffer.from(await res.arrayBuffer()); let json = null; try { json = JSON.parse(buf.toString()); } catch {}
    return { status: res.status, json, text: buf.toString(), headers: res.headers, buf };
  }
  async signIn(email, password = PW) {
    for (let i = 0; i < 5; i++) {
      const r = await this.req('POST', '/api/auth/sign-in', { email, password });
      if (r.status === 429) { await new Promise(s => setTimeout(s, 15000)); continue; }
      if (r.status >= 300) throw new Error(`sign-in ${email}: ${r.status} ${r.text.slice(0, 300)}`);
      return r;
    }
  }
}
export const log = (...a) => console.log(...a);
