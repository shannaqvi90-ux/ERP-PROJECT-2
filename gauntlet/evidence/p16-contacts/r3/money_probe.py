import json,sys,urllib.parse
sys.argv=['x']
exec(open('isolation_attack.py').read().split('A = sign_in')[0])
A = sign_in("admin@alnoor.example", "alnoor.example")
import uuid; t=uuid.uuid4().hex[:6]
base={"kind":"organisation","code":None,"nameEn":f"Money Probe {t} LLC","nameAr":f"فحص {t}","organisationId":None,"jobTitle":None,"email":None,"phone":None,"mobile":None,"website":None,"addressLine1":None,"addressLine2":None,"area":None,"city":None,"emirate":None,"poBox":None,"country":"AE","addressAr":None,"tags":[],"tradeLicenceNumber":None,"taxRegistrationNumber":None,"defaultCurrency":"USD","creditLimitAmount":"10000.005","creditLimitCurrency":"USD","creditLimitExchangeRate":None,"notes":None,"version":None}
for amt,rate in [("10000.005",None),("10000.00",None),("10000.00","3.6725"),("-5","3.6725"),("1e5","3.6725"),("10000.123456789","3.6725")]:
    st,b=call(A,"POST","/api/contacts/contacts",dict(base,nameEn=f"Money Probe {t} {amt} {rate} LLC",creditLimitAmount=amt,creditLimitExchangeRate=rate))
    d=json.loads(b); print(amt,rate,"->",st, d.get("creditLimit") if st==201 else (d.get("code"), json.dumps(d.get("errors"))[:200]), d.get("code") if st==201 else "")
