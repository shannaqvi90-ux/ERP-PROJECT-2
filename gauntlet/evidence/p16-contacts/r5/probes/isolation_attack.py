#!/usr/bin/env python3
"""Critic's own tenant-isolation attack, p16-contacts r4 (adapted from the r3 critic script): tenant A (alnoor) against tenant B (gulfsteel)."""
import base64, json, sys, time, urllib.request, urllib.error, urllib.parse, uuid

BASE = sys.argv[1] if len(sys.argv) > 1 else "http://localhost:21670"
PW = "Demo-Pass-2026"
out = []

def log(*a):
    s = " ".join(str(x) for x in a)
    print(s); out.append(s)

def call(tok, method, path, body=None, raw=None, headers=None, ctype="application/json"):
    h = {"X-Erp-Request": "1", "Authorization": f"Bearer {tok}"} if tok else {"X-Erp-Request": "1"}
    if headers: h.update(headers)
    data = None
    if raw is not None:
        data = raw; h["Content-Type"] = ctype
    elif body is not None:
        data = json.dumps(body).encode(); h["Content-Type"] = "application/json"
    req = urllib.request.Request(BASE + path, data=data, method=method, headers=h)
    try:
        with urllib.request.urlopen(req, timeout=120) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.read()

def sign_in(email, ws):
    st, b = call(None, "POST", "/api/auth/sign-in", {"email": email, "password": PW, "workspace": ws, "issueToken": True})
    assert st == 200, (st, b[:300])
    return json.loads(b)["token"]

A = sign_in("admin@alnoor.example", "alnoor.example")
B = sign_in("admin@gulfsteel.example", "gulfsteel.example")
tag = uuid.uuid4().hex[:8]
canary_name = f"Zqx Canary {tag} LLC"
canary_email = f"canary{tag}@zqx-b.example"
canary_trn = "1" + str(int(tag, 16))[:14].rjust(14, "7")
canary_phone = "+971 4 39" + str(int(tag[:4], 16) % 100000).rjust(5, "0")
st, defaults = call(B, "GET", "/api/contacts/contacts/defaults")
log("B defaults", st, defaults[:200])

def save_body(**kw):
    b = {"kind": "organisation", "code": None, "nameEn": canary_name, "nameAr": f"كناري {tag}", "organisationId": None,
         "jobTitle": None, "email": canary_email, "phone": canary_phone, "mobile": None, "website": None,
         "addressLine1": None, "addressLine2": None, "area": None, "city": "Dubai", "emirate": "dubai", "poBox": "12345",
         "country": "AE", "addressAr": None, "tags": [f"zqxtag{tag}"], "tradeLicenceNumber": f"TL{tag}",
         "taxRegistrationNumber": canary_trn, "defaultCurrency": "AED", "creditLimitAmount": "777123.45",
         "creditLimitCurrency": "AED", "creditLimitExchangeRate": None, "notes": f"secret note {tag}", "version": None}
    b.update(kw); return b

# r5: B gives its contact sequence its own format, so any reference of B's carries a marker
st, b = call(B, "GET", "/api/numbering/sequences?take=50")
bseq = [r for r in json.loads(b)["items"] if r["documentType"] == "contacts.contact"][0]
bprefix = f"ZQB{tag[:4].upper()}-"
st, b = call(B, "PUT", f"/api/numbering/sequences/{bseq['id']}", {"prefix": bprefix, "suffix": "", "padding": 7, "reset": "never", "gapless": True, "perBranch": False, "version": bseq["version"]})
log("B set sequence prefix", bprefix, st, b[:300])
st, b = call(B, "POST", "/api/contacts/contacts", save_body())
log("B create canary", st, b[:300])
canary = json.loads(b); cid = canary["id"]
# custom field on B's contacts
st, b = call(B, "POST", "/api/customfields/fields", {"recordType": "contacts.contacts", "labelEn": f"Zqx Secret {tag}", "labelAr": f"سر {tag}",
     "type": "text", "required": False, "default": None, "decimals": None, "options": None, "lookupTarget": None, "sortOrder": 0,
     "searchable": True, "isActive": True, "version": None})
log("B create custom field", st, b[:300])
field = json.loads(b) if st in (200, 201) else {}
fkey = field.get("key") or field.get("machineName") or field.get("name")
fid = field.get("id")
log("B field key", fkey, "id", fid)
if fkey:
    c2 = json.loads(call(B, "GET", f"/api/contacts/contacts/{cid}")[1])
    st, b = call(B, "PUT", f"/api/contacts/contacts/{cid}", save_body(version=c2["version"], customFields={fkey: f"cfvalue{tag}"}))
    log("B set custom value", st, b[:200])
# attachment
fname = f"zqx-{tag}.txt"
st, b = call(B, "POST", f"/api/attachments/contacts.contacts/{cid}/files", raw=f"secret file {tag}".encode(), headers={"X-File-Name": fname}, ctype="text/plain")
log("B attach", st, b[:300])
att = json.loads(b) if st in (200, 201) else {}
att_id = att.get("id") or (att.get("files") or [{}])[0].get("id") if isinstance(att, dict) else None
log("B attachment id", att_id)
# import session in B
csv = f"Name,Email\nZqx Imp {tag},imp{tag}@zqx-b.example\n".encode()
st, b = call(B, "POST", "/api/importexport/contacts.contacts/imports", raw=csv, headers={"X-File-Name": f"imp{tag}.csv"}, ctype="text/csv")
log("B import upload", st, b[:300])
imp = json.loads(b) if st in (200, 201) else {}
imp_id = imp.get("id")
# saved view in B
st, b = call(B, "POST", "/api/lists/contacts.contacts/views", {"name": f"Zqx view {tag}", "state": {}})
log("B saved view", st, b[:200])
view_id = json.loads(b).get("id") if st in (200, 201) else None

log("\n=== Attacks as tenant A ===")
canary_markers = [canary_name, canary_email, canary_trn, tag, bprefix, tag[:4].upper()]
leaks = []

def attack(label, method, path, body=None, raw=None, headers=None, ctype="application/json", ok_codes=None):
    st, b = call(A, method, path, body=body, raw=raw, headers=headers, ctype=ctype)
    text = b.decode("utf-8", "replace") if isinstance(b, (bytes, bytearray)) else str(b)
    found = [m for m in canary_markers if m and m in text]
    flag = "LEAK" if found else "ok"
    if found: leaks.append((label, found))
    log(f"[{flag}] {label}: {method} {path} -> {st} ({len(b)} bytes){' markers ' + str(found) if found else ''}")
    return st, text

attack("get B contact", "GET", f"/api/contacts/contacts/{cid}")
attack("put B contact", "PUT", f"/api/contacts/contacts/{cid}", save_body(nameEn="pwned", version=canary.get("version", 1)))
attack("archive B contact", "POST", f"/api/contacts/contacts/{cid}/archive")
attack("restore B contact", "POST", f"/api/contacts/contacts/{cid}/restore")
for q in [canary_name, canary_email, canary_trn, f"zqxtag{tag}", f"TL{tag}", f"cfvalue{tag}", tag]:
    attack(f"list search {q}", "GET", "/api/contacts/contacts?search=" + urllib.parse.quote(q))
attack("list filter tags", "GET", "/api/contacts/contacts?filter=" + urllib.parse.quote(f"tags eq 'zqxtag{tag}'"))
if fkey:
    attack("list filter B custom field", "GET", "/api/contacts/contacts?filter=" + urllib.parse.quote(f"{fkey} eq 'cfvalue{tag}'"))
    attack("list filter B custom field (cf.)", "GET", "/api/contacts/contacts?filter=" + urllib.parse.quote(f"cf.{fkey} eq 'cfvalue{tag}'"))
attack("tags endpoint", "GET", "/api/contacts/contacts/tags?search=zqxtag")
attack("duplicates name", "GET", "/api/contacts/contacts/duplicates?nameEn=" + urllib.parse.quote(canary_name))
attack("duplicates email", "GET", "/api/contacts/contacts/duplicates?email=" + urllib.parse.quote(canary_email))
attack("duplicates trn", "GET", "/api/contacts/contacts/duplicates?taxRegistrationNumber=" + canary_trn)
attack("duplicates phone", "GET", "/api/contacts/contacts/duplicates?phone=" + urllib.parse.quote(canary_phone))
attack("person in B org", "POST", "/api/contacts/contacts", save_body(kind="person", nameEn=f"A person {tag}x", email=None, phone=None, taxRegistrationNumber=None, organisationId=cid, tags=[], creditLimitAmount=None, notes=None))
attack("card report json", "GET", f"/api/reports/run/contacts.contactCard?contact={cid}")
attack("card report csv", "GET", f"/api/reports/run/contacts.contactCard?contact={cid}&format=csv")
attack("list report csv search", "GET", "/api/reports/lists/contacts.contacts?format=csv&search=" + urllib.parse.quote(canary_name))
attack("list report csv all cols", "GET", "/api/reports/lists/contacts.contacts?format=csv&filter=" + urllib.parse.quote("isActive eq true") + "&search=zqx")
attack("audit record B", "GET", f"/api/audit/records/{cid}")
attack("audit log search", "GET", "/api/audit/log?search=" + urllib.parse.quote(canary_name))
attack("attachments of B contact", "GET", f"/api/attachments/contacts.contacts/{cid}/files")
attack("attachments list search", "GET", "/api/attachments/contacts.contacts/files?search=" + urllib.parse.quote(fname))
attack("attach to B contact", "POST", f"/api/attachments/contacts.contacts/{cid}/files", raw=b"evil", headers={"X-File-Name": "evil.txt"}, ctype="text/plain")
if att_id:
    attack("download B file", "GET", f"/api/attachments/contacts.contacts/files/{att_id}/content")
    attack("delete B file", "DELETE", f"/api/attachments/contacts.contacts/files/{att_id}")
if fid:
    attack("get B custom field", "GET", f"/api/customfields/fields/{fid}")
    attack("put B custom field", "PUT", f"/api/customfields/fields/{fid}", {"recordType": "contacts.contacts", "labelEn": "pwned", "labelAr": "pwned", "type": "text", "required": False, "default": None, "decimals": None, "options": None, "lookupTarget": None, "sortOrder": 0, "searchable": True, "isActive": False, "version": field.get("version", 1)})
attack("custom fields list", "GET", "/api/customfields/fields?recordType=contacts.contacts")
attack("list definition", "GET", "/api/lists/contacts.contacts/definition")
if imp_id:
    attack("get B import", "GET", f"/api/importexport/contacts.contacts/imports/{imp_id}")
    attack("B import errors", "GET", f"/api/importexport/contacts.contacts/imports/{imp_id}/errors")
    attack("B import mapping", "PUT", f"/api/importexport/contacts.contacts/imports/{imp_id}/mapping", {"columns": []})
    attack("run B import", "POST", f"/api/importexport/contacts.contacts/imports/{imp_id}/run", {})
    attack("delete B import", "DELETE", f"/api/importexport/contacts.contacts/imports/{imp_id}")
attack("imports list", "GET", "/api/importexport/contacts.contacts/imports")
if view_id:
    attack("get B view", "GET", f"/api/lists/contacts.contacts/views/{view_id}")
    attack("delete B view", "DELETE", f"/api/lists/contacts.contacts/views/{view_id}")
attack("views list", "GET", "/api/lists/contacts.contacts/views")
attack("list xlsx export search", "GET", "/api/reports/lists/contacts.contacts?format=xlsx&search=" + urllib.parse.quote(canary_name))
attack("list pdf export search", "GET", "/api/reports/lists/contacts.contacts?format=pdf&search=" + urllib.parse.quote(canary_name))
attack("duplicates by B code", "GET", "/api/contacts/contacts/duplicates?code=" + urllib.parse.quote(canary.get("code") or "CT-000001"))
attack("A create with B's code (uniqueness oracle)", "POST", "/api/contacts/contacts", save_body(nameEn=f"A code probe {tag}", code="CT-950000", email=None, phone=None, taxRegistrationNumber=None, tags=[], notes=None))
attack("list ids filter", "GET", "/api/contacts/contacts?filter=" + urllib.parse.quote(f"id eq '{cid}'"))
attack("list organisation filter", "GET", "/api/contacts/contacts?filter=" + urllib.parse.quote(f"organisationId eq '{cid}'"))
# tenant-switch header
attack("get B contact with X-Tenant-Id", "GET", f"/api/contacts/contacts/{cid}", headers={"X-Tenant-Id": "0190a000-0000-7000-8000-000000000002"})
attack("list with X-Tenant-Id", "GET", "/api/contacts/contacts?search=zqx", headers={"X-Tenant-Id": "0190a000-0000-7000-8000-000000000002", "X-Tenant": "gulfsteel"})
# import into A that names B's contact id as organisation
csv2 = f"Name,Kind,Organisation\nA imp person {tag},person,{cid}\nA imp2 {tag},person,{canary_name}\n".encode()
st, b = call(A, "POST", "/api/importexport/contacts.contacts/imports", raw=csv2, headers={"X-File-Name": "a.csv"}, ctype="text/csv")
log("A import upload naming B org", st, b[:400].decode("utf-8", "replace"))

log("\n=== r5 numbering attacks ===")
attack("sequences list", "GET", "/api/numbering/sequences?take=200")
attack("sequences search B prefix", "GET", "/api/numbering/sequences?search=" + urllib.parse.quote(bprefix))
attack("get B contact sequence", "GET", f"/api/numbering/sequences/{bseq['id']}")
attack("put B contact sequence", "PUT", f"/api/numbering/sequences/{bseq['id']}", {"prefix": "PWN-", "suffix": "", "padding": 6, "reset": "never", "gapless": True, "perBranch": False, "version": bseq["version"]})
attack("sequences csv export", "GET", "/api/reports/lists/numbering.sequences?format=csv")
st, t = attack("A create (auto reference)", "POST", "/api/contacts/contacts", save_body(nameEn=f"A auto ref {tag}", email=None, phone=None, taxRegistrationNumber=None, tags=[], notes=None, creditLimitAmount=None))
try: log("A auto reference", json.loads(t).get("code"))
except Exception: pass
attack("A webhooks list", "GET", "/api/integrations/webhooks")
attack("A audit log contacts", "GET", "/api/audit/log?search=" + urllib.parse.quote(bprefix))
st, b = call(B, "GET", f"/api/contacts/contacts/{cid}")
log("B canary reference", json.loads(b).get("code"))
st, b = call(B, "GET", f"/api/numbering/sequences/{bseq['id']}")
log("B sequence after A's attacks", st, b[:300])
log("\n=== Canary after attack (as B) ===")
st, b = call(B, "GET", f"/api/contacts/contacts/{cid}")
after = json.loads(b)
log("B canary", st, after["nameEn"], "active", after["isActive"], "version", after["version"], "credit", after.get("creditLimit"))
if att_id:
    st, b = call(B, "GET", f"/api/attachments/contacts.contacts/files/{att_id}/content")
    log("B file still there", st, b[:60])
if fid:
    st, b = call(B, "GET", f"/api/customfields/fields/{fid}")
    log("B field", st, b[:200])
log("\nLEAKS:", leaks if leaks else "none")
log(json.dumps({"tag": tag, "cid": cid, "fid": fid, "fkey": fkey, "att_id": att_id, "imp_id": imp_id, "view_id": view_id}))
open(sys.argv[2] if len(sys.argv) > 2 else "/home/shan/evidence-staging/p16-contacts/r5/isolation-attack.txt", "w").write("\n".join(out) + "\n")
