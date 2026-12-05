import json,sys,time,urllib.parse
sys.argv=['x']
exec(open('isolation_attack.py').read().split('A = sign_in')[0])
A = sign_in("admin@alnoor.example", "alnoor.example")
iid="01a242a1-18cc-7a78-8bf1-f3d6581af97a"
st,b=call(A,"GET",f"/api/importexport/contacts.contacts/imports/{iid}"); v=json.loads(b)["version"]
st,b=call(A,"POST",f"/api/importexport/contacts.contacts/imports/{iid}/run",{"onError":"skip","dryRun":False,"onDuplicate":"create","version":v}); print("run",st,b[:300])
for i in range(30):
    st,b=call(A,"GET",f"/api/importexport/contacts.contacts/imports/{iid}"); d=json.loads(b)
    if d["status"] not in ("uploaded","queued","running","checking","importing"): break
    time.sleep(1)
print(d["status"], d["rowsImported"], d["rowsFailed"], json.dumps(d["issues"],ensure_ascii=False)[:800])
st,b=call(A,"GET","/api/contacts/contacts?search="+urllib.parse.quote("A imp")); print(b[:800].decode())
