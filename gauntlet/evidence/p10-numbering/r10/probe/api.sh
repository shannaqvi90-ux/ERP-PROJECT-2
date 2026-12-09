B=http://localhost:21050
tok() { curl -s -X POST $B/api/auth/sign-in -H 'X-Erp-Request: 1' -H 'Content-Type: application/json' -d "{\"email\":\"$1\",\"password\":\"Demo-Pass-2026\",\"issueToken\":true}" | python3 -c "import sys,json; print(json.load(sys.stdin).get('token',''))"; }
