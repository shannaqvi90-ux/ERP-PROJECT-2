import { session } from './lib.mjs';
const [email, lang, path] = process.argv.slice(2);
const A = await session(email, lang);
const r = await A.get(path); console.log(r.s, r.t.slice(0, 3000));
