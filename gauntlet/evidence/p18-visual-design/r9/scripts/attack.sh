#!/usr/bin/env bash
# Tenant B (gulfsteel) against tenant A (alnoor) through the API, on p18's surface (look, saved views) and contacts.
B=http://localhost:21850; J=/tmp/claude-1000/-home-shan-ERP-PROJECT-2/05653939-cfaa-424f-8082-bbd46d0114d5/scratchpad/jar
signin() { rm -f $J.$1; curl -s -c $J.$1 -b $J.$1 -H 'content-type: application/json' -H 'X-Erp-Request: 1' -X POST $B/api/auth/sign-in -d "{\"email\":\"$2\",\"password\":\"Demo-Pass-2026\"}" -w " sign-in $2 [%{http_code}]\n" | cut -c1-300; }
req() { local who=$1; shift; local m=$1; shift; local u=$1; shift; curl -s -b $J.$who -c $J.$who -H 'content-type: application/json' -H 'X-Erp-Request: 1' -X $m "$B$u" "$@" -w "\n[%{http_code}]"; }
signin a admin@alnoor.example; signin b admin@gulfsteel.example; signin n noaccess@alnoor.example
ASESS=$(req a GET /api/auth/session 2>/dev/null | head -1); echo "A session: ${ASESS:0:400}"
AID=$(echo "$ASESS" | grep -o '"userId":"[^"]*"\|"id":"[^"]*"' | head -1 | cut -d'"' -f4); echo AID=$AID
echo "--- B reads A's user"; req b GET /api/identity/users/$AID | tail -c 120; echo
echo "--- B changes look naming A in body, query and header"
req b PUT "/api/identity/me/look?userId=$AID&tenantId=alnoor" -H "X-Tenant-Id: alnoor" -d "{\"userId\":\"$AID\",\"id\":\"$AID\",\"tenantId\":\"alnoor\",\"theme\":\"hc\",\"density\":\"comfortable\"}" | tail -c 200; echo
ACID=$(req a GET '/api/contacts/contacts?take=1' | head -1 | grep -o '"id":"[^"]*"' | head -1 | cut -d'"' -f4); echo "A contact $ACID"
echo "--- B reads A contact"; req b GET /api/contacts/contacts/$ACID | tail -c 120; echo
echo "--- A reads own contact"; req a GET /api/contacts/contacts/$ACID | tail -c 20; echo
echo "--- B contacts total"; req b GET '/api/contacts/contacts?take=1' | grep -o '"total[a-zA-Z]*":[0-9]*' | head -2
echo "--- A views"; AV=$(req a GET /api/lists/contacts.contacts/views | head -1); echo "${AV:0:300}"
AVID=$(echo "$AV" | grep -o '"id":"[^"]*"' | head -1 | cut -d'"' -f4); echo AVID=$AVID
echo "--- B reads/changes/deletes A view"; req b GET /api/lists/contacts.contacts/views/$AVID | tail -c 100; echo; req b GET /api/lists/contacts.contacts/shared-views/$AVID | tail -c 100; echo
req b PUT /api/lists/contacts.contacts/shared-views/$AVID -d '{"name":"pwned","definition":{}}' | tail -c 100; echo
req b DELETE /api/lists/contacts.contacts/shared-views/$AVID | tail -c 100; echo
echo "--- B views (names)"; req b GET /api/lists/contacts.contacts/views | head -1 | grep -o '"name[A-Za-z]*":"[^"]*"' | head
echo "--- noaccess look"; req n PUT /api/identity/me/look -d '{"theme":"light","density":"compact"}' | tail -c 120; echo
echo "--- anonymous look"; curl -s -X PUT $B/api/identity/me/look -H 'X-Erp-Request: 1' -H 'content-type: application/json' -d '{"theme":"light"}' -w "[%{http_code}]" | tail -c 100; echo
# r9: the endpoints the palette's record actions call, as tenant B on tenant A's records, and as A's read-only user
VID=$(req a GET '/api/identity/users?search=viewer%40alnoor.example&take=1' | head -1 | grep -o '"id":"[^"]*"' | head -1 | cut -d'"' -f4); echo "A viewer user $VID"
RID=$(req a GET '/api/identity/roles?take=50' | head -1 | grep -o '"id":"[^"]*"' | head -1 | cut -d'"' -f4); echo "A role $RID"
JID=$(req a GET '/api/jobs/jobs?take=1' | head -1 | grep -o '"id":"[^"]*"' | head -1 | cut -d'"' -f4); echo "A job $JID"
for who in b v; do
  [ $who = v ] && signin v viewer@alnoor.example
  echo "=== as $who"
  echo -n "archive A contact: "; req $who POST /api/contacts/contacts/$ACID/archive -d '{}' | tail -c 60; echo
  echo -n "restore A contact: "; req $who POST /api/contacts/contacts/$ACID/restore -d '{}' | tail -c 60; echo
  echo -n "reset A viewer password: "; req $who POST /api/identity/users/$VID/password -d '{"mode":"code"}' | tail -c 60; echo
  echo -n "revoke A viewer sessions: "; req $who POST /api/identity/users/$VID/sessions/revoke -d '{}' | tail -c 60; echo
  echo -n "copy A role: "; req $who POST /api/identity/roles/$RID/copy -d '{"nameEn":"x","nameAr":"x"}' | tail -c 60; echo
  echo -n "rerun A job: "; req $who POST /api/jobs/jobs/$JID/rerun -d '{}' | tail -c 60; echo
  echo -n "read A job output: "; req $who GET /api/jobs/jobs/$JID/output | tail -c 60; echo
done
echo -n "A contact still active: "; req a GET /api/contacts/contacts/$ACID | grep -o '"isActive":[a-z]*'
