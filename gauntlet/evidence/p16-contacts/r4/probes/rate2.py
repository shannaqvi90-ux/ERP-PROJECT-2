import json, uuid, datetime
from lib import *
A = sign_in("admin@alnoor.example", "alnoor.example")
B = sign_in("admin@gulfsteel.example", "gulfsteel.example")
today = datetime.date.today().isoformat()
def inuse(tok):
    st, b = call(tok, "GET", "/api/currency/currencies?take=500&filter=inUse%20eq%20true")
    j = json.loads(b); return st, [i.get("code") for i in j.get("items", [])][:60], j.get("total")
print("A in use", inuse(A)); print("B in use", inuse(B))
st, b = call(B, "POST", "/api/currency/rates", {"currency": "USD", "quoteCurrency": "AED", "rateDate": today, "rate": "7.77777777", "reference": "canaryB"})
print("B adds USD rate 7.77777777 today", st, b[:300])
st, b = call(A, "GET", f"/api/currency/rates/lookup?currency=USD&quoteCurrency=AED"); print("A lookup USD", st, b[:300])
st, b = call(A, "POST", "/api/contacts/contacts", body(nameEn="R4 rate probe A USD", creditLimitAmount="1000.00", creditLimitCurrency="USD"))
j = json.loads(b); print("A credit limit USD no rate", st, {k: j.get(k) for k in j if 'redit' in k or k in ('errors',)})
st, b = call(B, "POST", "/api/contacts/contacts", body(nameEn="R4 rate probe B USD", creditLimitAmount="1000.00", creditLimitCurrency="USD"))
j = json.loads(b); print("B credit limit USD no rate", st, {k: j.get(k) for k in j if 'redit' in k or k in ('errors',)})
