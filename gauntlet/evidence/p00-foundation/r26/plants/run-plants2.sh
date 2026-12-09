#!/usr/bin/env bash
# Critic p00 r26 (second plant run: the HTTP attack, list volume and non-interference under T26). Runs inside the toolbox: build the planted copy once, then filtered gate runs per plant.
# Plants (plants.diff) are inert unless CRITIC_PLANT names them.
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
for step in ${CRITIC_STEPS:-http26}; do
  case $step in
    v25)
      # The real listing (no stand-in dotnet): r25's one-letter listvolume typo, in the single table this round made.
      echo "=== V25-real start $(date -u +%T)"
      ( source build/list-tests.sh 2>/dev/null || true; source build/test-groups.sh
        sed -i 's/FullyQualifiedName~\$TG_LISTVOLUME_CLASS"/FullyQualifiedName~G1ListVolumeTest5"/' build/test-groups.sh; source build/test-groups.sh
        mkdir -p /tmp/v25; test_groups "$G" Erp.slnx 4 3 > /tmp/v25/table.txt; grep listvolume /tmp/v25/table.txt
        check_test_groups /tmp/v25 Erp.slnx /tmp/v25/table.txt; echo "check_test_groups exit $?" ) > /out/plant-V25-real.log 2>&1
      tail -8 /out/plant-V25-real.log ;;
    static25) run STATIC-T25 "$G" "$STRUCT" T25 ;;
    static26) run STATIC-T26 "$G" "$STRUCT" T26 ;;
    g1rest26) run G1REST-T26 "$G" "$G1REST" T26 ;;
    listvol26) run LISTVOL-T26 "$G" 'FullyQualifiedName~G1ListVolumeTests' T26 ;;
    http26)
      for k in 0 1 2 3; do run HTTP$k-T26 "$G" "Shard=$k" T26 & done; wait
      run HTTPJUDGE-T26 "$G" 'Judge=http-attack' T26 ;;
    ni26)
      for k in 0 1 2; do run NI$k-T26 "$G" "NiShard=$k" T26 & done; wait
      run NIJUDGE-T26 "$G" 'Judge=noninterference' T26 ;;
    p26) run G2-P26 "$G" 'FullyQualifiedName~Erp.Gates.Tests.G2' P26 ;;
    p26none) run G2-NONE "$G" 'FullyQualifiedName~Erp.Gates.Tests.G2' NONE ;;
    g26) run SELFHTTP-G26 "$G" 'Process=self-http' G26 ;;
  esac
done
echo "all done $(date -u +%T)"
