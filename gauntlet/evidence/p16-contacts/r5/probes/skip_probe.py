import json, time
from lib import *
B = sign_in("admin@gulfsteel.example", "gulfsteel.example")
out=[]
def log(*a):
    s=" ".join(str(x) for x in a); print(s); out.append(s)
st,b=call(B,"GET","/api/numbering/sequences?take=50"); seq=[r for r in json.loads(b)["items"] if r["documentType"]=="contacts.contact"][0]
start=seq["nextValue"]; log("sequence next", seq["nextNumber"])
rows=["Reference,Name"]+[f"CT-{v:06d},Migrated party {v}" for v in range(start, start+2100)]
st,b=call(B,"POST","/api/importexport/contacts.contacts/imports",raw=("\n".join(rows)+"\n").encode(),headers={"X-File-Name":"migrated.csv"},ctype="text/csv")
imp=json.loads(b); log("upload", st, imp.get("status"), [ (c["header"], c.get("field")) for c in imp.get("columns",[])])
st,b=call(B,"POST",f"/api/importexport/contacts.contacts/imports/{imp['id']}/run",{}); log("run", st, b[:200])
for i in range(120):
    st,b=call(B,"GET",f"/api/importexport/contacts.contacts/imports/{imp['id']}"); j=json.loads(b)
    if j.get("status") not in ("uploaded","queued","running","validating","importing"): break
    time.sleep(2)
log("import end", j.get("status"), {k:j.get(k) for k in ("rowCount","importedCount","failedCount","created","errors") if k in j})
t=time.time(); st,b=call(B,"POST","/api/contacts/contacts",body(nameEn="R5 after migration")); dt=time.time()-t
log("create after 2,100 migrated CT- references:", st, f"{dt:.1f} s", b[:500].decode('utf-8','replace'))
T2=sign_in("admin@gulfsteel.example","gulfsteel.example")
st,b=call(B,"POST","/api/contacts/contacts",body(nameEn="R5 after migration ar"),headers={"Accept-Language":"ar"}); log("same in Arabic:", st, b[:500].decode('utf-8','replace'))
st,b=call(B,"GET",f"/api/numbering/sequences/{seq['id']}"); log("sequence after", json.loads(b)["nextNumber"])
open("/home/shan/evidence-staging/p16-contacts/r5/skip-probe.txt","w").write("\n".join(out)+"\n")
