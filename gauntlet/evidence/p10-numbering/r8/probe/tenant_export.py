import sys, time, io, zipfile, json
sys.argv=[sys.argv[0],'/dev/null']
exec(open('api_attack.py').read().split("out = []")[0])
A = S("admin@alnoor.example"); B = S("admin@gulfsteel.example")
_, lb = B.j("GET", "/api/numbering/sequences?take=500")
bids = {r["id"] for r in lb["items"]}; bco = {r["companyId"] for r in lb["items"]}
st, e = A.j("POST", "/api/importexport/tenant-exports", {"format": "csv"})
print("start", st, str(e)[:200])
eid = e["id"]
for i in range(180):
    st, e = A.j("GET", f"/api/importexport/tenant-exports/{eid}")
    if e.get("status") in ("succeeded", "failed", "ready", "done", "completed"): break
    time.sleep(10)
print("state", e.get("status"), str(e)[:400])
st, b, h = A.req("POST", f"/api/importexport/tenant-exports/{eid}/download")
print("download", st, len(b))
z = zipfile.ZipFile(io.BytesIO(b))
names = [n for n in z.namelist() if "numbering" in n]
print("numbering files", names)
for n in names:
    t = z.read(n).decode()
    lines = t.splitlines()
    print(n, "rows", len(lines)-1, "B ids", sum(1 for x in bids if x in t), "B companies", sum(1 for x in bco if x in t), "B tenant", "0190a000-0000-7000-8000-000000000002" in t)
    print(lines[0][:300])
allt = b"".join(z.read(n) for n in z.namelist() if not n.endswith(('.pdf','.png','.jpg')))
print("any B seq id anywhere:", sum(1 for x in bids if x.encode() in allt), "B tenant id anywhere:", b"0190a000-0000-7000-8000-000000000002" in allt)
