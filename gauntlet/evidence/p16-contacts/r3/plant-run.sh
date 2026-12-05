#!/usr/bin/env bash
set -u
cd /home/shan/critic/p16-contacts-r3-plant
dotnet build Erp.slnx -c Release -v q -nologo 2>&1 | tail -3
export TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1
dotnet test tests/Erp.Gates.Tests/Erp.Gates.Tests.csproj -c Release --no-build --logger "console;verbosity=normal" \
  --filter "FullyQualifiedName~G1ProcessStateTests|FullyQualifiedName~G2PermissionTests|FullyQualifiedName~G2WriteSetTests|FullyQualifiedName~ContactsWriteSetTests|FullyQualifiedName~ReviewedPermissionMap|FullyQualifiedName~ReadPermissionWrites" 2>&1 | grep -v "^\s*$" | tail -80
dotnet build-server shutdown >/dev/null 2>&1
