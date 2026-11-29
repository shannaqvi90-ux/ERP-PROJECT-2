#!/bin/bash
# Critic p01 r17: the named tasks plus the two this harness's recent rounds touched, one invocation per task into one --out.
cd /home/shan/critic/p01-odoo-rig-r17/gauntlet/compare
export COMPARE_OURS_URL=http://localhost:20150
for t in find-record create-restricted-user custom-field-filter switch-to-arabic import-5000 follow-approval add-rate export-filtered-list; do
  echo "== $t $(date -u +%T)"
  node run.mjs --task $t --product both --out /home/shan/evidence-staging/p01-odoo-rig/r17/compare 2>&1 | grep -vE "^(warning|top the rig|    |Odoo deletes)"
done
