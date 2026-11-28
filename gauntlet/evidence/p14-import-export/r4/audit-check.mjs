// Critic p14 r4: the audit history of the contact changed by the create-only user's import.
const BASE='http://localhost:21450'; const id=process.argv[2];
const r0=await fetch(BASE+'/api/auth/sign-in',{method:'POST',headers:{'Content-Type':'application/json','X-Erp-Request':'1'},body:JSON.stringify({email:'admin@alnoor.example',password:'Demo-Pass-2026',issueToken:true})});
const t=(await r0.json()).token;
const r=await fetch(BASE+`/api/audit/records/${id}?type=contacts.contacts`,{headers:{'X-Erp-Request':'1',Authorization:'Bearer '+t}});
console.log(r.status, (await r.text()).slice(0,1500));
