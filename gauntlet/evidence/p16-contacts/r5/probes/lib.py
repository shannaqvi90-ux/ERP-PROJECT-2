import json, sys, urllib.request, urllib.error
BASE = "http://localhost:21670"
PW = "Demo-Pass-2026"
def call(tok, method, path, body=None, raw=None, headers=None, ctype="application/json"):
    h = {"X-Erp-Request": "1"}
    if tok: h["Authorization"] = f"Bearer {tok}"
    if headers: h.update(headers)
    data = None
    if raw is not None: data = raw; h["Content-Type"] = ctype
    elif body is not None: data = json.dumps(body).encode(); h["Content-Type"] = "application/json"
    req = urllib.request.Request(BASE + path, data=data, method=method, headers=h)
    try:
        with urllib.request.urlopen(req, timeout=180) as r: return r.status, r.read()
    except urllib.error.HTTPError as e: return e.code, e.read()
def sign_in(email, ws):
    st, b = call(None, "POST", "/api/auth/sign-in", {"email": email, "password": PW, "workspace": ws, "issueToken": True})
    assert st == 200, (st, b[:300]); return json.loads(b)["token"]
def body(**kw):
    b = {"kind": "organisation", "code": None, "nameEn": "X", "nameAr": None, "organisationId": None, "jobTitle": None,
         "email": None, "phone": None, "mobile": None, "website": None, "addressLine1": None, "addressLine2": None,
         "area": None, "city": None, "emirate": None, "poBox": None, "country": "AE", "addressAr": None, "tags": [],
         "tradeLicenceNumber": None, "taxRegistrationNumber": None, "defaultCurrency": "AED", "creditLimitAmount": None,
         "creditLimitCurrency": None, "creditLimitExchangeRate": None, "notes": None, "version": None}
    b.update(kw); return b
