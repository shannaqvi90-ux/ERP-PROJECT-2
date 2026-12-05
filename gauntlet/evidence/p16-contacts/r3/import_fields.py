import json,sys
sys.argv=['x']
exec(open('isolation_attack.py').read().split('A = sign_in')[0])
T = sign_in("admin.ar@alnoor.example", "alnoor.example")
st,b=call(T,"GET","/api/importexport/contacts.contacts/fields"); d=json.loads(b)
items = d if isinstance(d,list) else d.get("fields", d)
print(json.dumps(items,ensure_ascii=False)[:2500])
