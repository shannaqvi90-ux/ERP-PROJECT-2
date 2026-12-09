#!/usr/bin/env bash
# Critic's planted-gate run (p17 r2): runs the test classes that reach each plant.
set -u
cd /home/shan/critic/p17-module-switching-r2-plant
E=/home/shan/evidence-staging/p17-module-switching/r2/plants
dotnet test tests/Erp.Modules.Platform.Tests -c Release --no-build --logger "console;verbosity=normal" > $E/run-P1-platform-tests.log 2>&1; echo "platform tests exit $?"
dotnet test tests/Erp.Modules.Jobs.Tests -c Release --no-build --filter "FullyQualifiedName~ModuleSwitchJobTests" --logger "console;verbosity=normal" > $E/run-J1-jobs-switch-tests.log 2>&1; echo "jobs switch tests exit $?"
dotnet test tests/Erp.Gates.Tests -c Release --no-build --filter "FullyQualifiedName~ModuleSwitchGateTests|FullyQualifiedName~G1ProcessStateTests|FullyQualifiedName~G2PermissionTests|FullyQualifiedName~JobsWriteSetTests" --logger "console;verbosity=normal" > $E/run-gates.log 2>&1; echo "gates exit $?"
