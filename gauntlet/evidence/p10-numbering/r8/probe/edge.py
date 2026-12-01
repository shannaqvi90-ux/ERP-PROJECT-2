import sys, json
sys.argv=[sys.argv[0],'/dev/null']
exec(open('api_attack.py').read().split("out = []")[0])
A = S("admin@alnoor.example")
_, l = A.j("GET", "/api/numbering/sequences?take=500")
def seq(doc, co):
    return [r for r in l["items"] if r["documentType"]==doc and r["companyCode"]==co][0]
def put(r, **kw):
    cur = A.j("GET", f"/api/numbering/sequences/{r['id']}")[1]
    body = {"prefix": cur["prefix"], "suffix": cur["suffix"], "padding": cur["padding"], "reset": cur["reset"], "gapless": cur["gapless"], "perBranch": cur["perBranch"], "nextValue": None, "version": cur["version"]}
    body.update(kw)
    st, b = A.j("PUT", f"/api/numbering/sequences/{r['id']}", body)
    return st, (b.get("errors") or b.get("code") or b.get("title") or b.get("prefix")) if isinstance(b, dict) else b
inv = seq("sales.invoice", "ALN-AUH")
print("tax invoice AUH:", inv["prefix"], inv["reset"], inv["nextNumber"] if "nextNumber" in inv else "")
print("literal year never:", put(inv, prefix="INV-2026-", reset="never"))
print("monthly without MM:", put(seq("sales.order","ALN-AUH"), prefix="SO-{YYYY}-", reset="monthly"))
print("padding 13:", put(seq("sales.order","ALN-AUH"), padding=13))
print("bad chars:", put(seq("sales.order","ALN-AUH"), prefix="SO<script>"))
print("unknown token:", put(seq("sales.order","ALN-AUH"), prefix="SO-{DD}-"))
print("next below issued (QT DXB):", put(seq("sales.quotation","ALN-DXB"), nextValue=5))
print("stale version:", A.j("PUT", f"/api/numbering/sequences/{seq('sales.order','ALN-AUH')['id']}", {"prefix":"SO-","suffix":"","padding":5,"reset":"never","gapless":False,"perBranch":False,"nextValue":None,"version":0})[0])
print("gapless off on tax:", put(inv, gapless=False))
