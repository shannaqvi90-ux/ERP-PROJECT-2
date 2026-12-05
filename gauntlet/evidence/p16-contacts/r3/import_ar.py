import json,sys,time,urllib.parse
sys.argv=['x']
exec(open('isolation_attack.py').read().split('A = sign_in')[0])
T = sign_in("admin.ar@alnoor.example", "alnoor.example")
csv="الاسم,البريد الإلكتروني,الهاتف المتحرك,رقم التسجيل الضريبي\nشركة اختبار الاستيراد,not-an-email,0501112233,123\nمؤسسة ثانية,ok2@x.example,0501112244,100000000000003\n".encode()
st,b=call(T,"POST","/api/importexport/contacts.contacts/imports",raw=csv,headers={"X-File-Name":"ar.csv"},ctype="text/csv"); d=json.loads(b)
print(st, json.dumps([(c["header"],c["field"]) for c in d["columns"]],ensure_ascii=False), d.get("missingFields"))
st,b=call(T,"POST",f"/api/importexport/contacts.contacts/imports/{d['id']}/run",{"onError":"skip","dryRun":True,"onDuplicate":"create","version":d["version"]})
for i in range(20):
    st,b=call(T,"GET",f"/api/importexport/contacts.contacts/imports/{d['id']}"); r=json.loads(b)
    if r["status"] not in ("uploaded","queued","running","checking","importing"): break
    time.sleep(1)
print(r["status"], r["rowsValid"], r["rowsFailed"], json.dumps(r["issues"],ensure_ascii=False)[:900])
