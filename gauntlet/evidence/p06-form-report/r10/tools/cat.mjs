const BASE='http://localhost:20650';
const r=await fetch(BASE+'/api/auth/sign-in',{method:'POST',headers:{'Content-Type':'application/json','X-Erp-Request':'1'},body:JSON.stringify({email:'admin@alnoor.example',password:'Demo-Pass-2026',issueToken:true})});
const t=(await r.json()).token;
const c=await (await fetch(BASE+'/api/reports/catalog',{headers:{Authorization:'Bearer '+t,'X-Erp-Request':'1'}})).json();
console.log(JSON.stringify(c,null,1).slice(0,5000));
