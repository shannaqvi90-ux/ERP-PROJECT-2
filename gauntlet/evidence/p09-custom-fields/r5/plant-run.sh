#!/usr/bin/env bash
# Critic p09 r5: build the gate tests of the plant copy (L7 static definitions cache + P7 update needs only read)
# and run the gate classes that reach p09's surface.
cd /home/shan/critic/p09-custom-fields-r5-plant
export MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0 TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1
dotnet build tests/Erp.Gates.Tests -c Release -v q -nodeReuse:false -p:UseSharedCompilation=false 2>&1 | tail -3
dotnet test tests/Erp.Gates.Tests -c Release --no-build --logger "console;verbosity=normal" \
  --filter "FullyQualifiedName~G1ProcessStateTests|FullyQualifiedName~G2PermissionTests|FullyQualifiedName~CustomFieldGateTests|FullyQualifiedName~G2WriteSetTests" 2>&1
dotnet build-server shutdown >/dev/null 2>&1
