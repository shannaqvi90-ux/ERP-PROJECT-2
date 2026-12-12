"""Critic r4: contact references and the credit-limit rate lookup (this round's new code), per workspace and per company,
and tenant A (alnoor) against tenant B (gulfsteel)."""
import json, uuid, datetime
from lib import *
A = sign_in("admin@alnoor.example", "alnoor.example")
B = sign_in("admin@gulfsteel.example", "gulfsteel.example")
t = uuid.uuid4().hex[:6]
def create(tok, **kw):
    st, b = call(tok, "POST", "/api/contacts/contacts", body(nameEn=kw.pop("nameEn", f"R4 probe {t} {uuid.uuid4().hex[:4]}"), **kw))
    j = json.loads(b) if b and b[:1] == b"{" else {}
    return st, j
print("== references")
st, a1 = create(A); print("A create", st, a1.get("code"))
st, b1 = create(B); print("B create", st, b1.get("code"))
st, b2 = create(B, code="CT-950000"); print("B typed CT-950000", st, b2.get("code"))
st, b3 = create(B); print("B create after typed", st, b3.get("code"))
st, a2 = create(A); print("A create after B's typed counter jump", st, a2.get("code"), "(expected A's next, not CT-950001)")
st, wp = call(A, "GET", "/api/tenancy/workplace"); wp = json.loads(wp)
codes = []
for c in wp["companies"]:
    st, r = call(A, "PUT", "/api/tenancy/workplace", {"companyId": c["id"], "branchId": c["branches"][0]["id"] if c["branches"] else None})
    st, x = create(A); print("A in company", c["code"], "switch", st, "->", x.get("code")); codes.append(x.get("code"))
call(A, "PUT", "/api/tenancy/workplace", {"companyId": wp["companyId"], "branchId": wp["branchId"]})
print("consecutive across companies:", codes)
print("== rate lookup")
today = datetime.date.today().isoformat()
for cur in ["JPY", "CHF"]:
    st, b = call(A, "GET", f"/api/currency/rates/lookup?currency={cur}&quoteCurrency=AED"); print("A lookup", cur, st, b[:250])
    st, b = call(B, "GET", f"/api/currency/rates/lookup?currency={cur}&quoteCurrency=AED"); print("B lookup", cur, st, b[:250])
st, b = call(B, "POST", "/api/currency/rates", {"currency": "CHF", "quoteCurrency": "AED", "rateDate": today, "rate": "7.77777777", "reference": f"canary{t}"})
print("B adds CHF rate 7.77777777 today", st, b[:200])
st, x = create(A, creditLimitAmount="1000.00", creditLimitCurrency="CHF"); print("A credit limit CHF no rate", st, json.dumps(x)[:600])
st, y = create(B, creditLimitAmount="1000.00", creditLimitCurrency="CHF"); print("B credit limit CHF no rate", st, json.dumps({k: y.get(k) for k in y if 'redit' in k}))
