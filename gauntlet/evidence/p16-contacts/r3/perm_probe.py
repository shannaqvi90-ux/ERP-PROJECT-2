import json,sys,urllib.parse
sys.argv=['x']
exec(open('isolation_attack.py').read().split('A = sign_in')[0])
A = sign_in("admin@alnoor.example", "alnoor.example")
cs=json.loads(call(A,"GET","/api/contacts/contacts?take=1&search=trading")[1])["items"][0]; cid=cs["id"]
c=json.loads(call(A,"GET",f"/api/contacts/contacts/{cid}")[1])
body={k:c.get(k) for k in ["kind","code","nameEn","nameAr","organisationId","jobTitle","email","phone","mobile","website","addressLine1","addressLine2","area","city","emirate","poBox","country","addressAr","tags","tradeLicenceNumber","taxRegistrationNumber","defaultCurrency","notes","version"]}
body.update({"creditLimitAmount":None,"creditLimitCurrency":None,"creditLimitExchangeRate":None})
out=[]
for user in ["viewer@alnoor.example","noaccess@alnoor.example"]:
    T=sign_in(user,"alnoor.example")
    probes=[("GET","/api/contacts/contacts?take=1",None),("GET",f"/api/contacts/contacts/{cid}",None),("GET","/api/contacts/contacts/duplicates?nameEn=x",None),
      ("GET","/api/contacts/contacts/tags",None),("GET","/api/contacts/contacts/defaults",None),
      ("POST","/api/contacts/contacts",dict(body,nameEn="perm probe x",code=None,email=None,phone=None,mobile=None,taxRegistrationNumber=None,version=None)),
      ("PUT",f"/api/contacts/contacts/{cid}",body),("POST",f"/api/contacts/contacts/{cid}/archive",None),("POST",f"/api/contacts/contacts/{cid}/restore",None),
      ("GET",f"/api/reports/run/contacts.contactCard?contact={cid}",None),("GET","/api/reports/lists/contacts.contacts?format=csv&search=zzzz",None),
      ("GET",f"/api/attachments/contacts.contacts/{cid}/files",None),("POST",f"/api/attachments/contacts.contacts/{cid}/files","RAW"),
      ("GET","/api/importexport/contacts.contacts/imports",None),("POST","/api/importexport/contacts.contacts/imports","CSV"),
      ("GET","/api/importexport/contacts.contacts/template",None),("POST","/api/customfields/fields",{"recordType":"contacts.contacts","labelEn":"perm x","labelAr":"س","type":"text","required":False,"default":None,"decimals":None,"options":None,"lookupTarget":None,"sortOrder":0,"searchable":True,"isActive":True,"version":None})]
    for m,p,b in probes:
        if b=="RAW": st,r=call(T,m,p,raw=b"x",headers={"X-File-Name":"x.txt"},ctype="text/plain")
        elif b=="CSV": st,r=call(T,m,p,raw=b"Name\nx\n",headers={"X-File-Name":"x.csv"},ctype="text/csv")
        else: st,r=call(T,m,p,b)
        s=f"{user:28s} {m:5s} {p[:70]:70s} -> {st}"; print(s); out.append(s)
open("permission-probes.txt","w").write("\n".join(out)+"\n")
