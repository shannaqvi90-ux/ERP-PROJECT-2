#!/usr/bin/env bash
# critic p06 r10: planted run of the gate groups that reach the report surface (clone only)
set -uo pipefail
out=/out; mkdir -p $out /work
tar -C /src -cf - --exclude=bin --exclude=obj --exclude=node_modules --exclude=dist --exclude=.git . | tar -C /work -xf -
cd /work
dotnet restore Erp.slnx --verbosity quiet && dotnet build Erp.slnx -c Release --no-restore --verbosity quiet || exit 2
export DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0 DOTNET_GCgen0size=0x4000000 DOTNET_TieredPGO=0 ERP_TEST_PASSWORD_ITERATIONS=10000
export ERP_GATE_SHARD_DIR="$out/g1-http-shards"; mkdir -p $ERP_GATE_SHARD_DIR
gates=tests/Erp.Gates.Tests/Erp.Gates.Tests.csproj
in_groups="FullyQualifiedName!~G1HttpIsolation&FullyQualifiedName!~G1NonInterference&FullyQualifiedName!~G1ListVolumeTests&Process!=self-http&Process!=self-company&Process!=self-noninterference"
t() { local n=$1; shift; dotnet test "$@" -c Release --no-build --verbosity quiet --logger "trx;LogFilePrefix=$n" --logger "console;verbosity=normal" --results-directory $out/trx > $out/dotnet-$n.log 2>&1; echo "$n exit $?" | tee -a $out/summary.txt; }
cap=3
for k in 0 1 2 3; do while (( $(jobs -rp | wc -l) >= cap )); do wait -n; done; t http-$k $gates --filter "Shard=$k" & done
while (( $(jobs -rp | wc -l) >= cap )); do wait -n; done; t gates-rest $gates --filter "Load!=Timing&$in_groups" &
while (( $(jobs -rp | wc -l) >= cap )); do wait -n; done; t reports tests/Erp.Modules.Reports.Tests/Erp.Modules.Reports.Tests.csproj --filter "Load!=Timing" &
wait
t http-judge $gates --filter "Judge=http-attack"
