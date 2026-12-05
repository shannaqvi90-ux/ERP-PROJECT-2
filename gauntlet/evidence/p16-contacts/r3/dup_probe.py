import json,sys,urllib.parse
sys.argv=['x']
exec(open('isolation_attack.py').read().split('A = sign_in')[0])
A = sign_in("admin@alnoor.example", "alnoor.example")
print("== duplicate detection in A (own data)")
for q in ["sameMobile=00971544273034","sameMobile=0544273034","sameMobile=%2B971-54-427-3034","samePhone=0544273034","sameEmail=SHAMMA.AL.ROMAITHI.73519@MAIL.EXAMPLE","sameName=shamma%20waleed%20al-romaithi","sameNameAr="+urllib.parse.quote("شمه وليد الرميثي")]:
    st,b=call(A,"GET","/api/contacts/contacts/duplicates?"+q); d=json.loads(b); print(q, st, [(x["nameEn"],x["matches"]) for x in d])
print("== A asks for B's canary (tag a91cc607) through duplicates")
for q in ["sameName="+urllib.parse.quote("Zqx Canary a91cc607 LLC"),"sameNameAr="+urllib.parse.quote("كناري a91cc607"),"sameEmail=canarya91cc607%40zqx-b.example","samePhone="+urllib.parse.quote("+971 4 3943292"),"sameTaxNumber=177772837235207"]:
    st,b=call(A,"GET","/api/contacts/contacts/duplicates?"+q); print(q, st, b[:120])
B = sign_in("admin@gulfsteel.example", "gulfsteel.example")
print("== control: B asks the same of itself")
for q in ["sameName="+urllib.parse.quote("Zqx Canary a91cc607 LLC"),"sameEmail=canarya91cc607%40zqx-b.example","samePhone="+urllib.parse.quote("+971 4 3943292"),"sameTaxNumber=177772837235207"]:
    st,b=call(B,"GET","/api/contacts/contacts/duplicates?"+q); d=json.loads(b); print(q, st, [(x["nameEn"],x["matches"]) for x in d])
