#!/bin/bash
# Critic p11 r4: the gate classes that reach p11's surface, run against the planted clone (plant.diff).
set -u
cd /home/shan/critic/p11-attachments-r4-plant
export TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1 ERP_TEST_DB_DIRECT=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
dotnet test tests/Erp.Gates.Tests/Erp.Gates.Tests.csproj -nologo -v q --logger "trx;LogFileName=plant-gates.trx" --results-directory /home/shan/evidence-staging/p11-attachments/r4/plant-trx \
  --filter "FullyQualifiedName~G1AttachmentsAttackTests|FullyQualifiedName~AttachmentGateTests|FullyQualifiedName~AttachmentsWriteSetTests|FullyQualifiedName~G2PermissionTests|FullyQualifiedName~G1ProcessStateTests|FullyQualifiedName~G2CompanyRoleTests"
echo "gates exit $?"
dotnet test tests/Erp.Modules.Attachments.Tests/Erp.Modules.Attachments.Tests.csproj -nologo -v q --logger "trx;LogFileName=plant-attachments.trx" --results-directory /home/shan/evidence-staging/p11-attachments/r4/plant-trx
echo "attachments tests exit $?"
dotnet build-server shutdown >/dev/null 2>&1
