import json, urllib.parse
from lib import *
for email in ["admin@alnoor.example", "admin.ar@alnoor.example"]:
    T = sign_in(email, "alnoor.example")
    st, d = call(T, "GET", "/api/lists/contacts.contacts/definition"); d = json.loads(d)
    cols = [c.get("key") or c.get("field") for c in d.get("columns", [])]
    q = "format=csv&take=5&search=" + urllib.parse.quote("Abdullah Al Ameri") + "&columns=" + ",".join(cols)
    st, csv = call(T, "GET", "/api/reports/lists/contacts.contacts?" + q)
    header = csv.decode("utf-8-sig").splitlines()[0] if st == 200 else csv[:200]
    print(email, "export", st, "header:", header)
    st, b = call(T, "POST", "/api/importexport/contacts.contacts/imports", raw=csv, headers={"X-File-Name": "rt.csv"}, ctype="text/csv")
    j = json.loads(b) if st in (200, 201) else {}
    print("  import upload", st, "unmapped:", [c["header"] for c in j.get("columns", []) if not c.get("field")], "mapped:", len([c for c in j.get("columns", []) if c.get("field")]))
    if j.get("id"): call(T, "DELETE", f"/api/importexport/contacts.contacts/imports/{j['id']}")
