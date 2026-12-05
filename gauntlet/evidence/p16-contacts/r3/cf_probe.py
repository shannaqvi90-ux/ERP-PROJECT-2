import json,sys,urllib.parse
sys.argv=['x']
exec(open('isolation_attack.py').read().split('A = sign_in')[0])
A = sign_in("admin@alnoor.example", "alnoor.example")
st,b=call(A,"PUT","/api/tenancy/workplace",{"companyId":"018dca08-f081-7fd1-948e-d4e7216cf221","branchId":None})
import uuid; t=uuid.uuid4().hex[:6]
name=f"CF Rollback Probe {t} LLC"
body={"kind":"organisation","code":None,"nameEn":name,"nameAr":f"فحص {t}","organisationId":None,"jobTitle":None,"email":None,"phone":None,"mobile":None,"website":None,"addressLine1":None,"addressLine2":None,"area":None,"city":None,"emirate":None,"poBox":None,"country":"AE","addressAr":None,"tags":[],"tradeLicenceNumber":None,"taxRegistrationNumber":None,"defaultCurrency":"AED","creditLimitAmount":None,"creditLimitCurrency":None,"creditLimitExchangeRate":None,"notes":None,"version":None,"customFields":{"cfCustomerSegment":"no-such-option","cfCreditReview":"not a date"}}
st,b=call(A,"POST","/api/contacts/contacts",body); print("create with bad custom values", st, b[:400])
st,b=call(A,"GET","/api/contacts/contacts?search="+urllib.parse.quote(name)); print("contact exists after refusal?", json.loads(b)["total"])
st,b=call(A,"GET","/api/contacts/contacts?search=Numbering+Probe&take=3"); print(json.loads(b)["total"])
