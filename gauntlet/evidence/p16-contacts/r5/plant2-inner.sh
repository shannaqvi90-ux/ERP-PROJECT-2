#!/usr/bin/env bash
# Inside the test toolbox, as ./erp verify's dotnet stage: build the planted clone, then the four G1 HTTP attack shares and the judge.
set -u
mkdir -p /work && tar -C /src -cf - --exclude=bin --exclude=obj --exclude=node_modules --exclude=dist --exclude=.git . | tar -C /work -xf -
cd /work
dotnet restore Erp.slnx --verbosity quiet && dotnet build Erp.slnx -c Release --no-restore --verbosity quiet 2>&1 | tail -3
export DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0 DOTNET_GCgen0size=0x4000000 DOTNET_TieredPGO=0 ERP_TEST_PASSWORD_ITERATIONS=10000
export ERP_GATE_SHARD_DIR=/out/shards; rm -rf $ERP_GATE_SHARD_DIR; mkdir -p $ERP_GATE_SHARD_DIR
P=tests/Erp.Gates.Tests/Erp.Gates.Tests.csproj
echo "shards start $(date -u +%FT%TZ)"
for k in 0 1 2 3; do
  dotnet test $P -c Release --no-build --logger "console;verbosity=normal" --filter "Shard=$k" > /out/http-$k.log 2>&1 &
  pids[$k]=$!
done
for k in 0 1 2 3; do wait ${pids[$k]}; echo "http-$k exit $? $(date -u +%FT%TZ)"; done
dotnet test $P -c Release --no-build --logger "console;verbosity=normal" --filter "Judge=http-attack" > /out/http-judge.log 2>&1
echo "judge exit $? $(date -u +%FT%TZ)"
