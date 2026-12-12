#!/usr/bin/env bash
# Critic p00 r27. Runs inside the toolbox: build the planted copy once, then filtered gate runs per plant.
# Plants (plants.diff) are inert unless CRITIC_PLANT names them. (Reuse of the r26 critic's runner, steps changed.)
set -uo pipefail
mkdir -p /work && cd /src && tar -cf - --exclude=bin --exclude=obj --exclude=node_modules --exclude=.git --exclude=dist . | tar -C /work -xf -
cd /work
echo "build start $(date -u +%T) load $(cut -d' ' -f1 /proc/loadavg)"
dotnet restore Erp.slnx --verbosity quiet && dotnet build Erp.slnx -c Release --no-restore --verbosity quiet -m:8 || { echo BUILD FAILED; exit 1; }
echo "build end $(date -u +%T)"
export ERP_GATE_SHARD_DIR=/tmp/shards; mkdir -p $ERP_GATE_SHARD_DIR
G=tests/Erp.Gates.Tests/Erp.Gates.Tests.csproj
run() {
  local name="$1" proj="$2" filter="$3" env="$4"
  echo "=== $name (CRITIC_PLANT=$env) filter $filter start $(date -u +%T) load $(cut -d' ' -f1 /proc/loadavg)"
  CRITIC_PLANT="$env" dotnet test "$proj" -c Release --no-build --verbosity quiet --filter "$filter" --logger "console;verbosity=normal" > "/out/plant-$name.log" 2>&1
  local rc=$?
  echo "=== $name exit $rc end $(date -u +%T)"
  grep -E "^\s*(Failed|Passed|Skipped) [A-Z]|Failed!|Passed!|Total tests|No test matches" "/out/plant-$name.log" | grep -v '^\s*Passed ' | tail -30
  return $rc
}
STRUCT='FullyQualifiedName~G1ProcessStateTests|FullyQualifiedName~G1OutsideProcessStateTests|FullyQualifiedName~G1TenantSourceTests|FullyQualifiedName~ReachableStateFingerprintTests'
G1REST='FullyQualifiedName~Erp.Gates.Tests.G1&FullyQualifiedName!~G1HttpIsolation&FullyQualifiedName!~G1NonInterference&FullyQualifiedName!~G1ListVolume&Load!=Timing'
for step in ${CRITIC_STEPS:-static27 g1rest27 p27}; do
  case $step in
    static27) run STATIC-T27 "$G" "$STRUCT" T27 ;;
    g1rest27) run G1REST-T27 "$G" "$G1REST" T27 ;;
    http27)
      for k in 0 1 2 3; do run HTTP$k-T27 "$G" "Shard=$k" T27 & done; wait
      run HTTPJUDGE-T27 "$G" 'Judge=http-attack' T27 ;;
    p27) run G2-P27 "$G" 'FullyQualifiedName~Erp.Gates.Tests.G2' P27 ;;
    p27none) run G2-NONE "$G" 'FullyQualifiedName~Erp.Gates.Tests.G2' NONE ;;
    p27http)
      for k in 0 1 2 3; do run HTTP$k-P27 "$G" "Shard=$k" P27 & done; wait
      run HTTPJUDGE-P27 "$G" 'Judge=http-attack' P27 ;;
  esac
done
echo "all done $(date -u +%T)"
