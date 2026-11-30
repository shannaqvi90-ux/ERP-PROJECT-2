#!/usr/bin/env bash
# Critic p14 r5: runs the gate classes that reach plant A (import session cache served across workspaces), plant B (update-mode import run
# with no update permission check) and plant C (full export download cache served across workspaces), in the plant clone.
cd /home/shan/critic/p14-import-export-r5-plant
export TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1
dotnet test tests/Erp.Gates.Tests -c Release --logger "trx;LogFileName=plant.trx" --results-directory /home/shan/critic/p14-import-export-r5-plant/plant-results \
  --filter "FullyQualifiedName~G1ImportExportAttackTests|FullyQualifiedName~ImportExportWriteSetTests|FullyQualifiedName~G2PermissionTests|FullyQualifiedName~G1ProcessStateTests"
rc=$?
dotnet build-server shutdown >/dev/null 2>&1
exit $rc
