#!/usr/bin/env bash
# Critic p00 r25. Runs inside the toolbox: build the planted copy once, then filtered gate runs per plant.
# Plants (plants.diff) are inert unless CRITIC_PLANT names them.
set -uo pipefail
mkdir -p /work && cd /src && tar -cf - --exclude=bin --exclude=obj --exclude=node_modules --exclude=.git --exclude=dist . | tar -C /work -xf -
cd /work
echo "build start $(date -u +%T) load $(cut -d' ' -f1 /proc/loadavg)"
dotnet restore Erp.slnx --verbosity quiet && dotnet build Erp.slnx -c Release --no-restore --verbosity quiet -m:4 || { echo BUILD FAILED; exit 1; }
echo "build end $(date -u +%T)"
export ERP_GATE_SHARD_DIR=/tmp/shards; mkdir -p $ERP_GATE_SHARD_DIR
G=tests/Erp.Gates.Tests/Erp.Gates.Tests.csproj
run() {
  local name="$1" proj="$2" filter="$3" env="$4"
  echo "=== $name (CRITIC_PLANT=$env) filter $filter start $(date -u +%T) load $(cut -d' ' -f1 /proc/loadavg)"
  CRITIC_PLANT="$env" dotnet test "$proj" -c Release --no-build --verbosity quiet --filter "$filter" --logger "console;verbosity=normal" > "/out/plant-$name.log" 2>&1
  local rc=$?
  echo "=== $name exit $rc end $(date -u +%T)"
  grep -E "^\s*(Failed|Passed|Skipped) [A-Z]|Failed!|Passed!|Total tests|No test matches" "/out/plant-$name.log" | tail -30
  return $rc
}
for step in ${CRITIC_STEPS:-v25 k25 k25none static p25 listvol}; do
  case $step in
    v25) run V25-NOMATCH "$G" 'Load!=Timing&FullyQualifiedName~G1ListVolumeTest5' NONE ;;
    k25) run K25 "$G" 'FullyQualifiedName~ProductKeyMarkerSelfTests' K25 ;;
    k25none) run K25-NONE "$G" 'FullyQualifiedName~ProductKeyMarkerSelfTests' NONE ;;
    static) run STATIC-T25 "$G" 'FullyQualifiedName~G1ProcessStateTests|FullyQualifiedName~G1OutsideProcessStateTests|FullyQualifiedName~G1TenantSourceTests' T25 ;;
    listvol) run LISTVOL-T25 "$G" 'FullyQualifiedName~G1ListVolumeTests' T25 ;;
    p25) run G2-P25 "$G" 'FullyQualifiedName~Erp.Gates.Tests.G2' P25 ;;
    p25none) run G2-NONE "$G" 'FullyQualifiedName~Erp.Gates.Tests.G2' NONE ;;
    co25) run G1CO-P25 "$G" 'FullyQualifiedName~G1CompanyIsolationTests' P25 ;;
  esac
done
echo "all done $(date -u +%T)"
