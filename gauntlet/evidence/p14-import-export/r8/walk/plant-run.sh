#!/usr/bin/env bash
# Critic r8 plant runs: each plant applied alone to the plant clone, the gate classes that reach it run, then reverted.
set -u
S=/home/shan/evidence-staging/p14-import-export/r8
cd /home/shan/critic/p14-import-export-r8-plant
export ERP_TEST_PASSWORD_ITERATIONS=10000 TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1 DOTNET_TieredPGO=0 DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0
run() {
  local name=$1 diff=$2 filter=$3
  echo "=== $name $(date -u +%FT%TZ) filter: $filter"
  git checkout -q -- . && git apply "$diff" && git diff --stat
  rm -f "${TMPDIR:-/tmp}/erp-plant-l1-attachment-0.bin"
  dotnet build tests/Erp.Gates.Tests -c Release --verbosity quiet -nologo 2>&1 | tail -5
  dotnet test tests/Erp.Gates.Tests -c Release --no-build --filter "$filter" --logger "trx;LogFileName=$name.trx" --results-directory "$S/plant-results" 2>&1 | grep -vE '^\s*$' | tail -80
  echo "=== $name exit ${PIPESTATUS[0]} $(date -u +%FT%TZ)"
  git checkout -q -- .
}
run L1 "$S/plant-L1.diff" "FullyQualifiedName~G1ImportExportAttackTests"
run L2 "$S/plant-L2.diff" "FullyQualifiedName~G1ImportExportAttackTests"
run P1 "$S/plant-P1.diff" "FullyQualifiedName~G2PermissionTests|FullyQualifiedName~ImportExportWriteSetTests"
dotnet build-server shutdown >/dev/null 2>&1
