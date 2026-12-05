#!/usr/bin/env bash
# Critic p14 r6 plant run 2: only plant A (audit export page cache in a singleton instance, keyed by page start, not tenant).
set -u
cd /home/shan/critic/p14-import-export-r6-plant
export TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1 DOTNET_CLI_TELEMETRY_OPTOUT=1
dotnet build Erp.slnx -c Release -v q -nologo 2>&1 | tail -3
echo "== gates"
dotnet test tests/Erp.Gates.Tests -c Release --no-build -v q --logger "console;verbosity=normal" \
  --filter "FullyQualifiedName~G1ImportExportAttackTests|FullyQualifiedName~G1ProcessStateTests|FullyQualifiedName~TenantExportCoverageGateTests" 2>&1 | grep -v "^\s*at " | grep -A12 -E "Failed |Passed |Total tests" | head -120
echo "== module export tests"
dotnet test tests/Erp.Modules.ImportExport.Tests -c Release --no-build -v q --logger "console;verbosity=normal" \
  --filter "FullyQualifiedName~TenantExport" 2>&1 | grep -v "^\s*at " | grep -A12 -E "Failed |Total tests" | head -80
dotnet build-server shutdown >/dev/null 2>&1
