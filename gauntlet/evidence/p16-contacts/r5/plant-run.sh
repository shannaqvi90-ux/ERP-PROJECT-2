#!/usr/bin/env bash
# Critic p16-contacts r5: planted-fault gate run (L1 singleton cache leak on GET contact, P1 renumber behind read permission)
set -u
cd /home/shan/critic/p16-contacts-r5-plant
S=/home/shan/evidence-staging/p16-contacts/r5
export TESTCONTAINERS_HOST_OVERRIDE=127.0.0.1
export ERP_GATE_SHARD_DIR=$S/plant-shards; rm -rf $ERP_GATE_SHARD_DIR; mkdir -p $ERP_GATE_SHARD_DIR
P=tests/Erp.Gates.Tests/Erp.Gates.Tests.csproj
echo "static gates start $(date -u +%FT%TZ)"
dotnet test $P -c Release --no-build --logger "console;verbosity=normal" \
  --filter "FullyQualifiedName~G1ProcessStateTests|FullyQualifiedName~G1TenantSourceTests|FullyQualifiedName~G2PermissionTests|FullyQualifiedName~G2WriteSetTests|FullyQualifiedName~ContactsWriteSetTests|FullyQualifiedName~G1NumberingContractTests|FullyQualifiedName~ApiDescription|FullyQualifiedName~OpenApi" > $S/plant-static.log 2>&1
echo "static gates exit $? $(date -u +%FT%TZ)"
for k in 0 1 2 3; do
  dotnet test $P -c Release --no-build --logger "console;verbosity=normal" --filter "Shard=$k" > $S/plant-http-$k.log 2>&1 &
  pids[$k]=$!
done
for k in 0 1 2 3; do wait ${pids[$k]}; echo "http-$k exit $? $(date -u +%FT%TZ)"; done
dotnet test $P -c Release --no-build --logger "console;verbosity=normal" --filter "Judge=http-attack" > $S/plant-http-judge.log 2>&1
echo "judge exit $? $(date -u +%FT%TZ)"
dotnet build-server shutdown >/dev/null 2>&1
