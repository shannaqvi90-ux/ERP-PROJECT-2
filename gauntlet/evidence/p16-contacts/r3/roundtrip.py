import json,sys,urllib.parse
sys.argv=['x']
exec(open('isolation_attack.py').read().split('A = sign_in')[0])
for user,lang in [("admin.ar@alnoor.example","ar"),("admin@alnoor.example","en")]:
    T = sign_in(user, "alnoor.example")
    cols="nameEn,nameAr,kind,organisationId,email,phone,mobile,city,emirate,country,code,taxRegistrationNumber,tags,creditLimit,creditLimitCurrency"
    st,b=call(T,"GET",f"/api/reports/lists/contacts.contacts?format=csv&language={lang}&search=Shamma+Waleed+Al+Romaithi&columns={cols}")
    print(lang,"export",st); txt=b.decode("utf-8-sig","replace"); print(txt[:400])
    st,b=call(T,"POST","/api/importexport/contacts.contacts/imports",raw=b,headers={"X-File-Name":"rt.csv"},ctype="text/csv"); d=json.loads(b)
    print(lang,"re-import",st, json.dumps([(c["header"],c["field"]) for c in d.get("columns",[])],ensure_ascii=False), d.get("missingFields"))
    if d.get("id"): call(T,"DELETE",f"/api/importexport/contacts.contacts/imports/{d['id']}")
