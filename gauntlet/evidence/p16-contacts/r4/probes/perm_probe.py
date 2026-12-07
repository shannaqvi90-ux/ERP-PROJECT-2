import json
from lib import *
A = sign_in("admin@alnoor.example", "alnoor.example")
st, b = call(A, "POST", "/api/contacts/contacts", body(nameEn="R4 perm target")); c = json.loads(b); cid = c["id"]
for who in ["viewer", "noaccess"]:
    T = sign_in(f"{who}@alnoor.example", "alnoor.example")
    res = []
    for label, m, p, bd in [
        ("list", "GET", "/api/contacts/contacts?take=1", None), ("get", "GET", f"/api/contacts/contacts/{cid}", None),
        ("dups", "GET", "/api/contacts/contacts/duplicates?nameEn=x", None), ("defaults", "GET", "/api/contacts/contacts/defaults", None),
        ("tags", "GET", "/api/contacts/contacts/tags", None),
        ("create", "POST", "/api/contacts/contacts", body(nameEn="R4 perm create")),
        ("update", "PUT", f"/api/contacts/contacts/{cid}", body(nameEn="R4 perm upd", version=c["version"])),
        ("archive", "POST", f"/api/contacts/contacts/{cid}/archive", None), ("restore", "POST", f"/api/contacts/contacts/{cid}/restore", None),
        ("export csv", "GET", "/api/reports/lists/contacts.contacts?format=csv&take=1", None),
        ("card", "GET", f"/api/reports/run/contacts.contactCard?contact={cid}", None),
        ("import upload", "POST", "/api/importexport/contacts.contacts/imports", None)]:
        if label == "import upload":
            st, _ = call(T, m, p, raw=b"Name\nx\n", headers={"X-File-Name": "x.csv"}, ctype="text/csv")
        else:
            st, _ = call(T, m, p, bd)
        res.append(f"{label}={st}")
    print(who, " ".join(res))
st, b = call(A, "GET", f"/api/contacts/contacts/{cid}"); print("target after probes: name", json.loads(b)["nameEn"], "active", json.loads(b)["isActive"])
