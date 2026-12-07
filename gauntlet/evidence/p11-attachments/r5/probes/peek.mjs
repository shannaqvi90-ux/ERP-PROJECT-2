import { Client, log } from './lib.mjs';
const a = new Client('admin'); await a.signIn('admin@alnoor.example');
const s = await a.req('GET', '/api/auth/session'); log(JSON.stringify(s.json).slice(0, 600));
const c = await a.req('GET', '/api/tenancy/companies'); log(c.status, JSON.stringify(c.json).slice(0, 800));
const r = await a.req('GET', '/api/identity/roles?take=3'); log(r.status, JSON.stringify(r.json).slice(0, 500));
