#!/usr/bin/env bash
set -u
cd /home/shan/critic/p16-contacts-r4-plant
dotnet build Erp.slnx -c Release -v q -nologo 2>&1 | tail -3
export TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1
dotnet test tests/Erp.Gates.Tests/Erp.Gates.Tests.csproj -c Release --no-build --logger "console;verbosity=normal" \
  --filter "FullyQualifiedName~G1ProcessStateTests|FullyQualifiedName~G1TenantSourceTests|FullyQualifiedName~G2PermissionTests|FullyQualifiedName~G2WriteSetTests|FullyQualifiedName~ContactsWriteSetTests" 2>&1 > /home/shan/evidence-staging/p16-contacts/r4/plant-dotnet-full.log 2>&1; grep -a -E "^\s+(Failed|Passed) |Error Message|^\s{2,}[A-Za-z].*(endpoint|singleton|static|field|set_config|write|declares|outside|reviewed)" /home/shan/evidence-staging/p16-contacts/r4/plant-dotnet-full.log | head -200
dotnet build-server shutdown >/dev/null 2>&1
