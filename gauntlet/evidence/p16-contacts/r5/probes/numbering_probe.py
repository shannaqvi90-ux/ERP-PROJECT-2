import json, time, threading
from lib import *
B = sign_in("admin@gulfsteel.example", "gulfsteel.example")
out=[]
def log(*a):
    s=" ".join(str(x) for x in a); print(s); out.append(s)
def mk(name, **kw):
    t=time.time(); st,b=call(B,"POST","/api/contacts/contacts",body(nameEn=name, **kw)); dt=(time.time()-t)*1000
    j=json.loads(b) if b else {}
    return st, j.get("code") if st==201 else b[:400].decode('utf-8','replace'), j, dt
def put(c, **kw):
    full=json.loads(call(B,"GET",f"/api/contacts/contacts/{c['id']}")[1])
    upd=body(**{k: full.get(k) for k in body() if k in full}); upd.update(version=full["version"], creditLimitAmount=None, creditLimitCurrency=None); upd.update(kw)
    st,b=call(B,"PUT",f"/api/contacts/contacts/{c['id']}",upd); return st, json.loads(b).get("code") if st==200 else b[:300]
# reset gulfsteel's contact sequence back to the default format so the probe reads plainly
st,b=call(B,"GET","/api/numbering/sequences?take=50"); seq=[r for r in json.loads(b)["items"] if r["documentType"]=="contacts.contact"][0]
st,b=call(B,"PUT",f"/api/numbering/sequences/{seq['id']}",{"prefix":"CT-","suffix":"","padding":6,"reset":"never","gapless":True,"perBranch":False,"version":seq["version"]}); log("sequence back to CT- padding 6:", st, json.loads(b).get("nextNumber"))
# 1. r4 repro: change the reference of the newest; the next must not reuse it
st,code,c1,dt=mk("R5 reuse probe first"); log("1 first created", st, code, f"{dt:.0f} ms")
log("1 first's reference changed to VIP-R5:", *put(c1, code="VIP-R5"))
st,code2,c2,dt=mk("R5 reuse probe second"); log("1 second created", st, code2, "reused!" if code2==code else "not reused")
log("1 second's reference cleared:", *put(c2, code=None))
st,code3,c3,dt=mk("R5 reuse probe third"); log("1 third created", st, code3, "reused!" if code3 in (code,code2) else "not reused")
# 2. typed references ahead of the sequence are passed over
n=int(code3.split("-")[1])
ahead=[f"CT-{n+1:06d}", f"CT-{n+2:06d}"]
for a in ahead: st,cc,_,_=mk(f"R5 typed {a}", code=a); log("2 typed", a, st, cc)
st,cc,_,dt=mk("R5 after typed"); log("2 next automatic", st, cc, f"(expected CT-{n+3:06d})", f"{dt:.0f} ms")
st,cc,_,_=mk("R5 typed huge", code="CT-999999999999999999"); log("2 typed huge", st, cc)
st,cc,_,dt=mk("R5 after huge"); log("2 next automatic after huge", st, cc, f"{dt:.0f} ms")
# 3. typing the number the sequence shows next (a user copying the screen's preview)
st,b=call(B,"GET",f"/api/numbering/sequences/{seq['id']}"); nxt=json.loads(b)["nextNumber"]
st,cc,_,_=mk("R5 typed preview", code=nxt); log("3 typed the preview", nxt, st, cc)
st,cc,_,_=mk("R5 after preview"); log("3 next automatic", st, cc)
# 4. parallel creates
res=[]; 
def w(i):
    r=mk(f"R5 parallel {i}"); res.append((r[0], r[1]))
ts=[threading.Thread(target=w,args=(i,)) for i in range(12)]; [t.start() for t in ts]; [t.join() for t in ts]
codes=[r[1] for r in res]; log("4 parallel 12:", sorted(codes, key=str), "unique" if len(set(codes))==12 else "DUPLICATES", "statuses", sorted(set(r[0] for r in res)))
# 5. latency of plain creates
lat=[mk(f"R5 latency {i}")[3] for i in range(10)]; log("5 create latency ms", [round(x) for x in lat])
open("/home/shan/evidence-staging/p16-contacts/r5/numbering-probe.txt","w").write("\n".join(out)+"\n")
