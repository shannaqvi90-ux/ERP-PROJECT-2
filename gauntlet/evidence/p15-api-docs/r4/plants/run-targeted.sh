#!/usr/bin/env bash
# Targeted plant run (critic p15 r4): build the gate and integrations test projects, run the gate classes that reach p15's surface plus the integrations module tests.
set -u
cd "$1"
export TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1 DOTNET_CLI_TELEMETRY_OPTOUT=1
out="$2"
dotnet build tests/Erp.Gates.Tests -c Debug -v q -nologo > "$out.build.log" 2>&1 || { echo BUILD FAILED; tail -30 "$out.build.log"; exit 1; }
dotnet build tests/Erp.Modules.Integrations.Tests -c Debug -v q -nologo >> "$out.build.log" 2>&1 || { echo BUILD FAILED; tail -30 "$out.build.log"; exit 1; }
dotnet test tests/Erp.Gates.Tests --no-build -nologo --filter "${3:-(FullyQualifiedName~G1HttpIsolationShardTests&Shard=2)|FullyQualifiedName~G1ProcessStateTests|FullyQualifiedName~Erp.Gates.Tests.G2.}" --logger "console;verbosity=normal" > "$out.gates.log" 2>&1; echo "gates exit $?"
dotnet test tests/Erp.Modules.Integrations.Tests --no-build -nologo --logger "console;verbosity=normal" > "$out.integrations.log" 2>&1; echo "integrations exit $?"
dotnet build-server shutdown > /dev/null 2>&1
