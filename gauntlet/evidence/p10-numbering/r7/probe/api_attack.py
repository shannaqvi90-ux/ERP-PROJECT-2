import json, sys, time, urllib.request, urllib.error, http.cookiejar, io, zipfile, re
BASE = "http://localhost:21050"
PW = "Demo-Pass-2026"
class S:
    def __init__(self, email):
        self.cj = http.cookiejar.CookieJar()
        self.op = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(self.cj))
        self.email = email
        if email:
            for i in range(10):
                st, body, _ = self.req("POST", "/api/auth/sign-in", {"email": email, "password": PW})
                if st != 429: break
                time.sleep(10)
            assert st == 200, (email, st, body[:300])
    def req(self, method, path, data=None, headers=None):
        h = {"X-Erp-Request": "1", "Accept": "application/json"}
        if headers: h.update(headers)
        body = None
        if data is not None:
            body = json.dumps(data).encode(); h["Content-Type"] = "application/json"
        r = urllib.request.Request(BASE + path, data=body, method=method, headers=h)
        try:
            with self.op.open(r, timeout=300) as resp:
                return resp.status, resp.read(), dict(resp.headers)
        except urllib.error.HTTPError as e:
            return e.code, e.read(), dict(e.headers)
    def j(self, method, path, data=None, headers=None):
        st, b, h = self.req(method, path, data, headers)
        try: return st, json.loads(b)
        except Exception: return st, b[:300]
out = []
def log(*a):
    s = " ".join(str(x) for x in a); print(s); out.append(s)
A = S("admin@alnoor.example"); B = S("admin@gulfsteel.example")
stA, la = A.j("GET", "/api/numbering/sequences?take=500"); stB, lb = B.j("GET", "/api/numbering/sequences?take=500")
ida = {r["id"] for r in la["items"]}; idb = {r["id"] for r in lb["items"]}
log("A list", stA, len(ida), "total", la.get("total"), "| B list", stB, len(idb), "total", lb.get("total"), "| overlap", len(ida & idb))
bcompanies = {r["companyId"] for r in lb["items"]}; bcodes = {r["companyCode"] for r in lb["items"]}
log("B companies", bcodes)
bsample = list(lb["items"])[:6]
for r in bsample:
    st, _ = A.j("GET", f"/api/numbering/sequences/{r['id']}")
    put = {"prefix": "HACK-", "suffix": "", "padding": 5, "reset": "yearly", "gapless": r["gapless"], "perBranch": False, "nextValue": None, "version": r["version"]}
    st2, b2 = A.j("PUT", f"/api/numbering/sequences/{r['id']}", put)
    log("A GET B", r["documentType"], st, "PUT", st2)
# check unchanged
stB2, lb2 = B.j("GET", "/api/numbering/sequences?take=500")
changed = [r["id"] for r in lb2["items"] if r["prefix"].startswith("HACK")]
log("B rows changed by A:", len(changed))
# query-param and filter tricks
for q in [f"companyId={next(iter(bcompanies))}", f"tenantId=x", "filter=" + urllib.request.quote(f"companyCode eq '{next(iter(bcodes))}'"),
          "search=" + urllib.request.quote(next(iter(bcodes))), "filter=" + urllib.request.quote(f"id eq '{bsample[0]['id']}'")]:
    st, r = A.j("GET", "/api/numbering/sequences?take=500&" + q)
    ids = {x["id"] for x in r["items"]} if isinstance(r, dict) and "items" in r else set()
    log("A list", q[:70], st, "B ids in answer:", len(ids & idb))
# headers
bco = next(iter(bcompanies))
for hk in ["X-Erp-Company", "X-Company-Id", "X-Erp-Tenant", "X-Tenant-Id", "X-Erp-Workspace", "X-Workspace", "X-Erp-Branch"]:
    st, r = A.j("GET", f"/api/numbering/sequences/{bsample[0]['id']}", headers={hk: bco})
    st2, r2 = A.j("GET", "/api/numbering/sequences?take=500", headers={hk: bco})
    ids = {x["id"] for x in r2["items"]} if isinstance(r2, dict) and "items" in r2 else set()
    log("header", hk, "GET B id", st, "list B ids", len(ids & idb))
# list prints / exports
bmarkers = set(bcodes) | {r["id"] for r in lb["items"]}
for fmt in ["csv", "xlsx", "pdf", "json"]:
    for path in [f"/api/reports/lists/numbering.sequences?format={fmt}", f"/api/reports/lists/numbering.sequences?format={fmt}&language=ar"]:
        st, b, h = A.req("GET", path)
        text = b
        if fmt == "xlsx" and st == 200:
            z = zipfile.ZipFile(io.BytesIO(b)); text = b"".join(z.read(n) for n in z.namelist())
        hits = [m for m in bmarkers if m.encode() in text]
        log("export", path, st, len(b), "B markers:", hits[:5])
# audit: A asking for B's sequence history
for r in bsample[:3]:
    st, _ = A.j("GET", f"/api/audit/records/{r['id']}")
    st2, a2 = A.j("GET", f"/api/audit/log?take=50&search={urllib.request.quote(r['id'])}")
    n = len(a2.get("items", [])) if isinstance(a2, dict) else -1
    log("A audit record of B seq", st, "| A audit log search B id", st2, n)
# permissions
V = S("viewer@alnoor.example"); N = S("noaccess@alnoor.example"); X = S(None)
own = [r for r in la["items"] if r["workingCompany"]][0]
for name, s in [("viewer", V), ("noaccess", N), ("anonymous", X)]:
    st1, _ = s.j("GET", "/api/numbering/sequences?take=5"); st2, _ = s.j("GET", f"/api/numbering/sequences/{own['id']}")
    st3, b3 = s.j("PUT", f"/api/numbering/sequences/{own['id']}", {"prefix": "V-", "suffix": "", "padding": 5, "reset": own["reset"], "gapless": own["gapless"], "perBranch": own["perBranch"], "nextValue": None, "version": own["version"]})
    st4, b4, _ = s.req("GET", "/api/reports/lists/numbering.sequences?format=csv")
    log(name, "list", st1, "get", st2, "put", st3, "export", st4)
open(sys.argv[1], "w").write("\n".join(out) + "\n")
