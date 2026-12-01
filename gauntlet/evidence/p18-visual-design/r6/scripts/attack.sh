#!/usr/bin/env bash
# Tenant B (gulfsteel) attacks tenant A (alnoor) through the look endpoint and nearby surfaces.
B=http://localhost:21850
signin() { curl -s -c "$2" -H 'content-type: application/json' -H 'X-Erp-Request: 1' -d "{\"email\":\"$1\",\"password\":\"Demo-Pass-2026\"}" $B/api/auth/sign-in -o /tmp/claude-1000/-home-shan-ERP-PROJECT-2/05653939-cfaa-424f-8082-bbd46d0114d5/scratchpad/si.json -w '%{http_code}'; }
J=/tmp/claude-1000/-home-shan-ERP-PROJECT-2/05653939-cfaa-424f-8082-bbd46d0114d5/scratchpad
echo "A sign-in $(signin admin@alnoor.example $J/a.jar)"; AID=$(python3 -c "import json;print(json.load(open('$J/si.json'))['user']['id'])" 2>/dev/null); ATOK=$(python3 -c "import json;d=json.load(open('$J/si.json'));print(d.get('token') or '')"); head -c 300 $J/si.json; echo
echo "B sign-in $(signin admin@gulfsteel.example $J/b.jar)"; BTOK=$(python3 -c "import json;d=json.load(open('$J/si.json'));print(d.get('token') or '')"); TID_A=$(curl -s -b $J/a.jar $B/api/auth/session | python3 -c "import json,sys;print(json.load(sys.stdin)['tenant']['id'])")
echo "A user id $AID  A tenant $TID_A"
csrf() { grep -i csrf $1 | awk '{print $7}' | tail -1; }
for body in "{\"theme\":\"hc\",\"userId\":\"$AID\"}" "{\"theme\":\"hc\",\"id\":\"$AID\",\"tenantId\":\"$TID_A\"}"; do
  code=$(curl -s -o $J/r.json -w '%{http_code}' -X PUT -b $J/b.jar -H "X-CSRF-Token: $(csrf $J/b.jar)" -H 'content-type: application/json' -H 'X-Erp-Request: 1' -H "X-Tenant-Id: $TID_A" -d "$body" "$B/api/identity/me/look?userId=$AID&tenantId=$TID_A"); echo "B PUT look $body -> $code $(head -c 200 $J/r.json)"; done
echo "B GET A's user -> $(curl -s -o /dev/null -w '%{http_code}' -b $J/b.jar $B/api/identity/users/$AID)"
echo "B tags: $(curl -s -b $J/b.jar $B/api/contacts/contacts/tags | head -c 300)"
echo "A tags: $(curl -s -b $J/a.jar $B/api/contacts/contacts/tags | head -c 300)"
echo "noaccess PUT look -> $(signin noaccess@alnoor.example $J/n.jar >/dev/null; curl -s -o /dev/null -w '%{http_code}' -X PUT -b $J/n.jar -H "X-CSRF-Token: $(csrf $J/n.jar)" -H 'content-type: application/json' -H 'X-Erp-Request: 1' -d '{"theme":"hc"}' $B/api/identity/me/look)"
echo "anon PUT look -> $(curl -s -o /dev/null -w '%{http_code}' -X PUT -H 'content-type: application/json' -H 'X-Erp-Request: 1' -d '{"theme":"hc"}' $B/api/identity/me/look)"
