#!/usr/bin/env bash
# Critic p14 r6 plant run: build the planted clone and run the gate classes that reach p14's surface.
set -u
cd /home/shan/critic/p14-import-export-r6-plant
export TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1 DOTNET_CLI_TELEMETRY_OPTOUT=1
dotnet build Erp.slnx -c Release -v q -nologo 2>&1 | tail -5
echo "== gates"
dotnet test tests/Erp.Gates.Tests -c Release --no-build -v q --logger "console;verbosity=normal" \
  --filter "FullyQualifiedName~G1ImportExportAttackTests|FullyQualifiedName~G1ProcessStateTests|FullyQualifiedName~G2PermissionTests|FullyQualifiedName~TenantExportCoverageGateTests|FullyQualifiedName~ImportExportWriteSetTests" 2>&1 | grep -E "Passed |Failed |Total tests|Passed:|Failed:|Error Message|Assert|leak|PLANT|tenant-exports|numbering.counters" | head -150
echo "== module export tests"
dotnet test tests/Erp.Modules.ImportExport.Tests -c Release --no-build -v q --logger "console;verbosity=normal" \
  --filter "FullyQualifiedName~TenantExport" 2>&1 | grep -E "Passed |Failed |Total tests|Passed:|Failed:|Error Message|Assert" | head -80
dotnet build-server shutdown >/dev/null 2>&1
