import json,sys,urllib.parse
sys.argv=['x']
exec(open('isolation_attack.py').read().split('A = sign_in')[0])
A = sign_in("admin@alnoor.example", "alnoor.example"); B = sign_in("admin@gulfsteel.example", "gulfsteel.example")
st,b=call(B,"GET","/api/importexport/contacts.contacts/imports/01a242a1-14b5-78aa-9c76-4f23248da9d6"); print("B import after A's delete:",st,b[:120])
st,b=call(A,"GET","/api/importexport/contacts.contacts/imports/01a242a1-18cc-7a78-8bf1-f3d6581af97a"); d=json.loads(b); print(json.dumps(d)[:1500])
