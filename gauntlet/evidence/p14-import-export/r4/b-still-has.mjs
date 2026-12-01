const BASE='http://localhost:21450';
const r0=await fetch(BASE+'/api/auth/sign-in',{method:'POST',headers:{'Content-Type':'application/json','X-Erp-Request':'1'},body:JSON.stringify({email:'admin@gulfsteel.example',password:'Demo-Pass-2026',issueToken:true})});
const t=(await r0.json()).token;
const r=await fetch(BASE+`/api/importexport/contacts.contacts/imports/${process.argv[2]}`,{headers:{'X-Erp-Request':'1',Authorization:'Bearer '+t}});
const j=await r.json(); console.log('B reads its own import after A deleted it 3 times:', r.status, j.fileName, j.status);
