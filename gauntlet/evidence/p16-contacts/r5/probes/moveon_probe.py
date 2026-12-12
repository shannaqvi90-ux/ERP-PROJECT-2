import json, time
from lib import *
B = sign_in("admin@gulfsteel.example", "gulfsteel.example")
out=[]
def log(*a):
    s=" ".join(str(x) for x in a); print(s); out.append(s)
def seq():
    st,b=call(B,"GET","/api/numbering/sequences?take=50"); return [r for r in json.loads(b)["items"] if r["documentType"]=="contacts.contact"][0]
s=seq()
st,b=call(B,"PUT",f"/api/numbering/sequences/{s['id']}",{"prefix":"CT-","suffix":"","padding":6,"reset":"never","gapless":True,"perBranch":False,"nextValue":2200,"version":s["version"]})
log("gapless, move on to 2200:", st, json.loads(b)["errors"]["nextValue"][0]["message"])
s=seq()
st,b=call(B,"PUT",f"/api/numbering/sequences/{s['id']}",{"prefix":"CT-","suffix":"","padding":6,"reset":"never","gapless":False,"perBranch":False,"nextValue":2200,"version":s["version"]})
log("gapless off and move on to 2200 in one save:", st, (json.loads(b).get("nextNumber") if st==200 else b[:400].decode()))
if st!=200:
    s=seq(); st,b=call(B,"PUT",f"/api/numbering/sequences/{s['id']}",{"prefix":"CT-","suffix":"","padding":6,"reset":"never","gapless":False,"perBranch":False,"nextValue":None,"version":s["version"]}); log("gapless off:", st)
    s=seq(); st,b=call(B,"PUT",f"/api/numbering/sequences/{s['id']}",{"prefix":"CT-","suffix":"","padding":6,"reset":"never","gapless":False,"perBranch":False,"nextValue":2200,"version":s["version"]}); log("then move on:", st, json.loads(b).get("nextNumber") if st==200 else b[:300])
t=time.time(); st,b=call(B,"POST","/api/contacts/contacts",body(nameEn="R5 after move on")); log("create after move on", st, json.loads(b).get("code") if st==201 else b[:400], f"{time.time()-t:.2f} s")
open("/home/shan/evidence-staging/p16-contacts/r5/rewind-probe.txt","a").write("\n".join(out)+"\n")
