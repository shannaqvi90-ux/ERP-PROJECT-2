import json
from lib import *
B = sign_in("admin@gulfsteel.example", "gulfsteel.example")
st, b = call(B, "POST", "/api/contacts/contacts", body(nameEn="R4 reuse probe first")); c = json.loads(b); print("created", st, c["code"])
full = json.loads(call(B, "GET", f"/api/contacts/contacts/{c['id']}")[1])
upd = body(**{k: full.get(k) for k in body() if k in full}); upd.update(code="VIP-REUSE", version=full["version"], creditLimitAmount=None, creditLimitCurrency=None)
st, b = call(B, "PUT", f"/api/contacts/contacts/{c['id']}", upd); print("first's reference changed to VIP-REUSE", st, json.loads(b).get("code"))
st, b = call(B, "POST", "/api/contacts/contacts", body(nameEn="R4 reuse probe second")); d = json.loads(b); print("next new contact gets", st, d["code"], "(same number the first contact held before)")
