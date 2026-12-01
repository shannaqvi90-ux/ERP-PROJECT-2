#!/usr/bin/env bash
# r10 critic: planted clone (plants L10 + P10 + P11 in the audit module's endpoints). Build, then the quick classes
# (process state review, every G2 class, audit gate), the audit module's own tests; the G1 HTTP shards only if asked.
cd /home/shan/critic/p07-audit-r10-plant || exit 1
S=/home/shan/evidence-staging/p07-audit/r10/attack
echo "plant run start $(date -u +%FT%TZ) load $(cut -d' ' -f1-3 /proc/loadavg)"
dotnet build Erp.slnx -c Release > $S/plant-build.log 2>&1; echo "== build exit $? $(date -u +%FT%TZ)"
dotnet test tests/Erp.Gates.Tests -c Release --no-build --logger "console;verbosity=normal" \
  --filter "FullyQualifiedName~G1ProcessStateTests|FullyQualifiedName~G1OutsideProcessStateTests|FullyQualifiedName~G2|FullyQualifiedName~AuditGateTests" > $S/plant-quick.log 2>&1
echo "== quick exit $? $(date -u +%FT%TZ)"
dotnet test tests/Erp.Modules.Audit.Tests -c Release --no-build --logger "console;verbosity=normal" > $S/plant-audit-module.log 2>&1
echo "== audit module exit $? $(date -u +%FT%TZ)"
if [[ "${HTTP:-0}" == 1 ]]; then
  export ERP_GATE_SHARD_DIR=/home/shan/critic/p07-audit-r10-plant/.g1-http-shards
  rm -rf "$ERP_GATE_SHARD_DIR"; mkdir -p "$ERP_GATE_SHARD_DIR"
  run() { dotnet test tests/Erp.Gates.Tests -c Release --no-build --logger "console;verbosity=normal" --filter "$1" > "$S/plant-http-$2.log" 2>&1; echo "== $2 exit $? $(date -u +%FT%TZ)"; }
  run "Shard=0" s0 & run "Shard=1" s1 & run "Shard=2" s2 & wait
  run "Shard=3" s3
  run "Judge=http-attack" judge
fi
echo "plant run end $(date -u +%FT%TZ) load $(cut -d' ' -f1-3 /proc/loadavg)"
dotnet build-server shutdown >/dev/null 2>&1
