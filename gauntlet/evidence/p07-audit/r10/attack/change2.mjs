// Critic p07 r10: one user-made contact change (job title) by the given person, for the export check.
import { session } from './lib.mjs';
const [email, lang, title] = process.argv.slice(2);
const A = await session(email, lang);
const list = await A.get('/api/contacts/contacts?take=3');
const d = (await A.get(`/api/contacts/contacts/${list.j.items[1].id}`)).j;
const body = { ...d, jobTitle: title, creditLimitAmount: d.creditLimit?.amount ?? null, creditLimitCurrency: d.creditLimit?.currency ?? null, creditLimitExchangeRate: d.creditLimit?.exchangeRate ?? null };
const r = await A.put(`/api/contacts/contacts/${d.id}`, body);
console.log('put', r.s, d.nameEn, '->', r.j?.jobTitle ?? r.t.slice(0, 300));
