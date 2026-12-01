import sys, json, urllib.parse
sys.argv=[sys.argv[0],'/dev/null']
exec(open('api_attack.py').read().split("out = []")[0])
A = S("admin@alnoor.example")
for lang in ("en","ar"):
  for t in ("numbering.sequences","numbering.counters"):
    f = urllib.parse.quote(f"recordType eq '{t}'")
    st, r = A.j("GET", f"/api/audit/log?take=4&sort=-occurredAt&filter={f}", headers={"Accept-Language": lang})
    print(lang, t, st, "total", r.get("total") if isinstance(r, dict) else r)
    for it in (r.get("items", []) if isinstance(r, dict) else [])[:4]:
        print("  ", json.dumps({k: it.get(k) for k in ("record","recordAr","recordCode","action","changes","fieldNames")}, ensure_ascii=False)[:500])
