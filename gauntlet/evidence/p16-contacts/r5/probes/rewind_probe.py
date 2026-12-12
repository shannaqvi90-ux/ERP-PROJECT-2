import json, time
from lib import *
B = sign_in("admin@gulfsteel.example", "gulfsteel.example")
out=[]
def log(*a):
    s=" ".join(str(x) for x in a); print(s); out.append(s)
def seq():
    st,b=call(B,"GET","/api/numbering/sequences?take=50"); return [r for r in json.loads(b)["items"] if r["documentType"]=="contacts.contact"][0]
s=seq(); log("before", s["nextNumber"])
st,b=call(B,"PUT",f"/api/numbering/sequences/{s['id']}",{"prefix":"CT-","suffix":"","padding":6,"reset":"never","gapless":True,"perBranch":False,"nextValue":2,"version":s["version"]})
log("rewind nextValue to 2 (CT-000002 was issued to 'R5 reuse probe first', whose reference is now VIP-R5):", st, b[:400].decode('utf-8','replace'))
st,b=call(B,"POST","/api/contacts/contacts",body(nameEn="R5 after rewind")); log("create after rewind", st, json.loads(b).get("code") if st==201 else b[:400])
s=seq(); st,b=call(B,"PUT",f"/api/numbering/sequences/{s['id']}",{"prefix":"CT-","suffix":"","padding":6,"reset":"never","gapless":True,"perBranch":False,"nextValue":2200,"version":s["version"]})
log("move on to 2200:", st, json.loads(b).get("nextNumber") if st==200 else b[:300])
t=time.time(); st,b=call(B,"POST","/api/contacts/contacts",body(nameEn="R5 after move on")); log("create after move on", st, json.loads(b).get("code") if st==201 else b[:400], f"{time.time()-t:.2f} s")
open("/home/shan/evidence-staging/p16-contacts/r5/rewind-probe.txt","w").write("\n".join(out)+"\n")
