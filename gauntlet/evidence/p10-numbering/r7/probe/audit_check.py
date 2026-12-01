import sys; sys.argv=[sys.argv[0],'/dev/null']
exec(open('api_attack.py').read().split("out = []")[0])
A = S("admin@alnoor.example"); B = S("admin@gulfsteel.example")
_, lb = B.j("GET", "/api/numbering/sequences?take=5")
bid = lb["items"][0]["id"]
print("A ->", A.j("GET", f"/api/audit/records/{bid}"))
print("B ->", str(B.j("GET", f"/api/audit/records/{bid}"))[:600])
