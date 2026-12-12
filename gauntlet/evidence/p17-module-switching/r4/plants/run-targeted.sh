#!/usr/bin/env bash
# Targeted plant run: build the two test projects and run the gate classes on p17's surface plus the platform module tests.
set -u
cd "$1"
export TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1 DOTNET_CLI_TELEMETRY_OPTOUT=1
out="$2"
dotnet build tests/Erp.Gates.Tests -c Debug -v q -nologo > "$out.build.log" 2>&1 || { echo BUILD FAILED; tail -30 "$out.build.log"; exit 1; }
dotnet build tests/Erp.Modules.Platform.Tests -c Debug -v q -nologo >> "$out.build.log" 2>&1 || { echo BUILD FAILED; tail -30 "$out.build.log"; exit 1; }
dotnet test tests/Erp.Gates.Tests --no-build -nologo --filter "${3:-FullyQualifiedName~G1ProcessStateTests|FullyQualifiedName~G2OperatorConsoleTests|FullyQualifiedName~ModuleSwitchGateTests}" --logger "console;verbosity=normal" > "$out.gates.log" 2>&1; echo "gates exit $?"
dotnet test tests/Erp.Modules.Platform.Tests --no-build -nologo --logger "console;verbosity=normal" > "$out.platform.log" 2>&1; echo "platform exit $?"
dotnet build-server shutdown > /dev/null 2>&1
