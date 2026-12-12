// Critic p00 r27: where does B's tenant id appear in A's own audit log answer?
const BASE='http://localhost:20050';
const r=await fetch(`${BASE}/api/auth/sign-in`,{method:'POST',headers:{'X-Erp-Request':'1','Content-Type':'application/json'},body:JSON.stringify({email:'admin@alnoor.example',password:'Demo-Pass-2026'})});
const c=r.headers.get('set-cookie').match(/erp_session=([^;]+)/)[1];
const t=await (await fetch(BASE+'/api/audit/log',{headers:{'X-Erp-Request':'1',Cookie:`erp_session=${c}`}})).text();
const id='0190a000-0000-7000-8000-000000000002'; let i=t.indexOf(id); let n=0;
while(i>=0&&n<3){console.log('...'+t.slice(Math.max(0,i-400),i+120)+'...\n');i=t.indexOf(id,i+1);n++;}
