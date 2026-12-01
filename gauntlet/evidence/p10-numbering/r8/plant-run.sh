#!/usr/bin/env bash
set -o pipefail
cd /home/shan/critic/p10-numbering-r8-plant
export TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1 ERP_TEST_DB_DIRECT=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
dotnet build tests/Erp.Gates.Tests/Erp.Gates.Tests.csproj -c Release -v q -nologo || exit 3
dotnet test tests/Erp.Gates.Tests/Erp.Gates.Tests.csproj -c Release --no-build --logger "console;verbosity=normal" \
  --filter "FullyQualifiedName~G2PermissionTests|FullyQualifiedName~NumberingWriteSetTests|FullyQualifiedName~G1NumberingContractTests|FullyQualifiedName~G1HttpIsolationTests|FullyQualifiedName~AuditGateTests"
