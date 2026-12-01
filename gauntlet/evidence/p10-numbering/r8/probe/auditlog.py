import sys, json
sys.argv=[sys.argv[0],'/dev/null']
exec(open('api_attack.py').read().split("out = []")[0])
A = S("admin@alnoor.example")
st, r = A.j("GET", "/api/audit/log?take=8&sort=-occurredAt")
print(st)
for it in r.get("items", [])[:8]:
    print(json.dumps({k: it.get(k) for k in ("occurredAt","recordType","record","recordCode","recordRoute","action","actorName","changes")}, ensure_ascii=False)[:700])
