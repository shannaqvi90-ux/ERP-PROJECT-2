#!/usr/bin/env bash
# Critic p03 r15: planted clone (three server plants at once, each aimed at different gate tests) - targeted gate classes
# and the identity module tests, in the toolbox container, built as verify's dotnet stage builds.
set -uo pipefail
tar -C /src -cf - --exclude=bin --exclude=obj --exclude=node_modules --exclude=dist --exclude=test-results --exclude=playwright-report --exclude=.git . | tar -C /work -xf -
cd /work
dotnet restore Erp.slnx --verbosity quiet && dotnet build Erp.slnx -c Release --no-restore --verbosity quiet || { echo BUILD FAILED; exit 3; }
export DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0 DOTNET_GCgen0size=0x4000000 DOTNET_TieredPGO=0 ERP_TEST_PASSWORD_ITERATIONS=10000
f="Load!=Timing&(FullyQualifiedName~G1DatabaseIsolationTests|FullyQualifiedName~G1ReviewedLookupTests|FullyQualifiedName~G2PermissionTests|FullyQualifiedName~G2AccountTakeoverTests|FullyQualifiedName~AttachmentsWriteSetTests)"
dotnet test tests/Erp.Gates.Tests/Erp.Gates.Tests.csproj -c Release --no-build --verbosity quiet --filter "$f" --logger "console;verbosity=normal" > /out/gates.log 2>&1; echo "gates exit $?"
dotnet test tests/Erp.Modules.Identity.Tests/Erp.Modules.Identity.Tests.csproj -c Release --no-build --verbosity quiet --filter "Load!=Timing" --logger "console;verbosity=normal" > /out/identity.log 2>&1; echo "identity exit $?"
