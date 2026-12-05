import json,sys,urllib.parse
sys.argv=['x']
exec(open('isolation_attack.py').read().split('A = sign_in')[0])
A = sign_in("admin@alnoor.example", "alnoor.example")
st,b=call(A,"GET","/api/tenancy/workplace"); w=json.loads(b); print("workplace", st, w["companyId"], [c["code"] for c in w["companies"]])
import uuid; t=uuid.uuid4().hex[:6]
def mk(n):
    body={"kind":"organisation","code":None,"nameEn":f"Numbering Probe {t} {n} LLC","nameAr":f"ترقيم {t} {n}","organisationId":None,"jobTitle":None,"email":None,"phone":None,"mobile":None,"website":None,"addressLine1":None,"addressLine2":None,"area":None,"city":None,"emirate":None,"poBox":None,"country":"AE","addressAr":None,"tags":[],"tradeLicenceNumber":None,"taxRegistrationNumber":None,"defaultCurrency":"AED","creditLimitAmount":None,"creditLimitCurrency":None,"creditLimitExchangeRate":None,"notes":None,"version":None}
    st,b=call(A,"POST","/api/contacts/contacts",body); d=json.loads(b); return st, d.get("code")
for c in w["companies"]:
    st,b=call(A,"PUT","/api/tenancy/workplace",{"companyId":c["id"],"branchId":None})
    print("switch to", c["code"], st)
    for i in range(2): print("  create ->", mk(f"{c['code']}-{i}"))
