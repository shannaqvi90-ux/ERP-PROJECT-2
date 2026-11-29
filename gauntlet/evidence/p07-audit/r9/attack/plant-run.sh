#!/usr/bin/env bash
# r9 critic: planted clone (plants L9 + P9). First the quick classes (process state review, G2 permissions, audit module),
# then the G1 HTTP attack the way ./erp verify runs it: four shares (3 at once), then the judge.
cd /home/shan/critic/p07-audit-r9-plant || exit 1
S=/home/shan/evidence-staging/p07-audit/r9/attack
echo "plant run start $(date -u +%FT%TZ) load $(cut -d' ' -f1-3 /proc/loadavg)"
dotnet test tests/Erp.Gates.Tests -c Release --no-build --logger "console;verbosity=normal" \
  --filter "FullyQualifiedName~G1ProcessStateTests|FullyQualifiedName~G1OutsideProcessStateTests|FullyQualifiedName~G2PermissionTests|FullyQualifiedName~G2" > $S/plant-quick.log 2>&1
echo "== quick exit $? $(date -u +%FT%TZ)"
dotnet test tests/Erp.Modules.Audit.Tests -c Release --no-build --logger "console;verbosity=normal" > $S/plant-audit-module.log 2>&1
echo "== audit module exit $? $(date -u +%FT%TZ)"
export ERP_GATE_SHARD_DIR=/home/shan/critic/p07-audit-r9-plant/.g1-http-shards
rm -rf "$ERP_GATE_SHARD_DIR"; mkdir -p "$ERP_GATE_SHARD_DIR"
run() { dotnet test tests/Erp.Gates.Tests -c Release --no-build --logger "console;verbosity=normal" --filter "$1" > "$S/plant-http-$2.log" 2>&1; echo "== $2 exit $? $(date -u +%FT%TZ)"; }
run "Shard=0" s0 & run "Shard=1" s1 & run "Shard=2" s2 & wait
run "Shard=3" s3
run "Judge=http-attack" judge
echo "plant run end $(date -u +%FT%TZ) load $(cut -d' ' -f1-3 /proc/loadavg)"
dotnet build-server shutdown >/dev/null 2>&1
