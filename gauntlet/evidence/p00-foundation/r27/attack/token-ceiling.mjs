// Critic p00 r27: an API token's permission ceiling, through the kernel's session handler (bearer).
const BASE='http://localhost:20050';
const r=await fetch(`${BASE}/api/auth/sign-in`,{method:'POST',headers:{'X-Erp-Request':'1','Content-Type':'application/json'},body:JSON.stringify({email:'admin@alnoor.example',password:'Demo-Pass-2026'})});
const c=r.headers.get('set-cookie').match(/erp_session=([^;]+)/)[1];
const t=await (await fetch(BASE+'/api/integrations/tokens',{method:'POST',headers:{'X-Erp-Request':'1','Content-Type':'application/json',Cookie:`erp_session=${c}`},body:JSON.stringify({tokenName:'crit-ceiling-'+Date.now().toString(36),permissions:['contacts.contacts.read'],expiresInDays:1})})).json();
const secret=t.secret??t.token??Object.values(t).find(v=>typeof v==='string'&&v.startsWith('erpt_'));
console.log('token made', !!secret);
for (const p of ['/api/contacts/contacts?take=1','/api/identity/users?take=1','/api/identity/roles?take=1','/api/audit/log?take=1','/api/integrations/tokens']) {
  const a=await fetch(BASE+p,{headers:{Authorization:`Bearer ${secret}`}}); console.log('bearer token', p, a.status);
}
const b=await fetch(BASE+'/api/contacts/contacts',{method:'POST',headers:{Authorization:`Bearer ${secret}`,'Content-Type':'application/json'},body:JSON.stringify({kind:'person',nameEn:'x'})}); console.log('bearer token POST contact', b.status);
