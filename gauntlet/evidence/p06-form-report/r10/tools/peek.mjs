const BASE='http://localhost:20650';
const who=process.argv[2], path=process.argv[3], needle=process.argv[4];
const r=await fetch(BASE+'/api/auth/sign-in',{method:'POST',headers:{'Content-Type':'application/json','X-Erp-Request':'1'},body:JSON.stringify({email:who,password:'Demo-Pass-2026',issueToken:true})});
const t=(await r.json()).token;
const res=await fetch(BASE+path,{headers:{Authorization:'Bearer '+t,'X-Erp-Request':'1'}});
const text=await res.text();
console.log(res.status, text.length);
let i=-1, n=0; while((i=text.indexOf(needle,i+1))>=0 && n<4){ console.log('...'+text.slice(Math.max(0,i-300),i+150).replace(/\n/g,' | ')+'...'); n++; }
