#!/usr/bin/env bash
cd /home/shan/critic/p16-contacts-r3-plant
dotnet build Erp.slnx -c Release -v q -nologo 2>&1 | tail -3
export TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1
dotnet test tests/Erp.Gates.Tests/Erp.Gates.Tests.csproj -c Release --no-build --logger "console;verbosity=normal" \
  --filter "FullyQualifiedName~ContactsWriteSetTests|FullyQualifiedName~G2WriteSetTests" 2>&1 | grep -v "^\s*at \|^\s*$"
dotnet build-server shutdown >/dev/null 2>&1
