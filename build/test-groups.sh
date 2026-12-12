# The .NET test groups of ./erp verify's dotnet stage: what they are, the check that they are every test
# exactly once and each test in the group meant for it, the schedule that runs them, and the check that
# each group ran exactly the tests it listed. Sourced by build/verify-inside.sh (after the build);
# tested, with planted faults, by build/test-groups.test.mjs.
#
# Round 26 (critic p00 r25, plant V25): the partition check and the schedule each had their own copy of
# every group's filter, and a group's run was judged by `dotnet test`'s exit code alone. A one-letter
# typo in the schedule's listvolume filter ('...~G1ListVolumeTest5') matched no test, `dotnet test`
# exited 0 ('No test matches the given testcase filter'), the group was written 'passed', and
# G1ListVolumeTests (the only gate that caught a planted tenant leak that round) silently never ran.
# Now:
#   - one table (test_groups) is the only place a group's filter is written; the listing and the
#     schedule both read it;
#   - every group must select at least one test, and the gate classes that have a group of their own
#     must be in exactly that group (rules written apart from the filters, so a typo in a filter cannot
#     agree with itself);
#   - after a group runs, the tests its trx files hold must be the tests it listed (same test methods,
#     at least as many results): a group that ran nothing, or less than it listed, fails.

# Class names the group filters select on. The membership rules below repeat them as literals on
# purpose: they are the second source a filter is checked against.
TG_LISTVOLUME_CLASS=G1ListVolumeTests
TG_HTTP_CLASS=G1HttpIsolation
TG_NI_CLASS=G1NonInterference
# Measured order of the non-interference shares in their light lane, longest first (owner decision #70, B).
TG_NI_ORDER="2 0 1"

# test_groups <gates project> <solution> <http shards> <ni shards>: one line per group,
# "name|lane|project|filter", in the order they are scheduled: light (lanes of their own beside the heavy
# groups, longest first), heavy (at most ERP_VERIFY_TEST_GROUPS at once, longest first), judge (after
# every other group has ended). The measured wall minutes (alone runs of 2026-12-03 and 2026-12-04, and
# p00 r27's two of 2026-12-10) are noted beside each.
test_groups() {
  local gates="$1" solution="$2" http_shards="$3" ni_shards="$4" k order=() p
  local in_groups="FullyQualifiedName!~$TG_HTTP_CLASS&FullyQualifiedName!~$TG_NI_CLASS&FullyQualifiedName!~$TG_LISTVOLUME_CLASS"
  local selftests=(self-http self-company self-noninterference)
  for p in "${selftests[@]}"; do in_groups="$in_groups&Process!=$p"; done
  echo "listvolume|light|$gates|Load!=Timing&FullyQualifiedName~$TG_LISTVOLUME_CLASS"   # 39 to 46 min (r27: 42 to 45)
  # The measured order when it names every share once, else the shares in turn.
  read -r -a order <<<"$TG_NI_ORDER"
  if [[ "$(printf '%s\n' "${order[@]}" | sort -n | tr '\n' ' ')" != "$(seq 0 $((ni_shards - 1)) | tr '\n' ' ')" ]]; then
    mapfile -t order < <(seq 0 $((ni_shards - 1)))
  fi
  for k in "${order[@]}"; do echo "ni-$k|light|$gates|NiShard=$k"; done                    # 13 to 43 min
  for ((k = 0; k < http_shards; k++)); do echo "http-$k|heavy|$gates|Shard=$k"; done          # r27: 34 to 56 min; round 28 rebalanced to about 42 each
  echo "gates-rest|heavy|$gates|Load!=Timing&$in_groups"                                      # 31 to 35 min (r27: 33 to 35)
  echo "self-http|heavy|$gates|Process=self-http"                                             # 26 to 32 min (r27: 22 to 26)
  echo "self-company|heavy|$gates|Process=self-company"                                       # 10 to 11 min
  echo "self-noninterference|heavy|$gates|Process=self-noninterference"                       # 6 to 7 min
  echo "projects|heavy|$solution|Load!=Timing&FullyQualifiedName!~Erp.Gates.Tests"            # 4 min
  echo "http-judge|judge|$gates|Judge=http-attack"
  echo "ni-judge|judge|$gates|Judge=noninterference"
}

# Membership rules, "test name pattern :: group name pattern" (extended regular expressions, whole name
# and whole group name): every listed test whose name matches the first must be in a group whose name
# matches the second. Written as literals, apart from the filters above.
TG_RULES=(
  '^Erp\.Gates\.Tests\.G1\.G1ListVolumeTests\. :: listvolume'
  '^Erp\.Gates\.Tests\.G1\.G1HttpIsolation(Shard)?Tests\. :: http-[0-9]+|http-judge'
  '^Erp\.Gates\.Tests\.G1\.G1NonInterference(Shard)?Tests\. :: ni-[0-9]+|ni-judge'
  '^Erp\.Gates\.Tests\.SelfTests\.NonInterferenceSelfTests\. :: self-noninterference'
  '^Erp\.Gates\.Tests\. :: listvolume|http-[0-9]+|http-judge|ni-[0-9]+|ni-judge|gates-rest|self-http|self-company|self-noninterference'
)
# And the reverse, "group name pattern :: test name pattern": every test in a group whose name matches the
# first must match the second (or, when the second starts with '!', must not match the rest).
TG_GROUP_RULES=(
  'projects :: !^Erp\.Gates\.Tests\.'
  'self-(http|company|noninterference) :: ^Erp\.Gates\.Tests\.SelfTests\.'
  'listvolume :: ^Erp\.Gates\.Tests\.G1\.G1ListVolumeTests\.'
  'http-([0-9]+|judge) :: ^Erp\.Gates\.Tests\.G1\.G1HttpIsolation(Shard)?Tests\.'
  'ni-([0-9]+|judge) :: ^Erp\.Gates\.Tests\.G1\.G1NonInterference(Shard)?Tests\.'
)

# tg_rule <test pattern> <group pattern> <direction> <tests-by-group file>: prints the tests that break the
# rule. Patterns go through the environment, not awk -v (which would read '\.' as an escape). A rule awk
# cannot run is an error (exit 2), never a rule that holds.
tg_rule() {
  TG_P="$1" TG_G="^($2)\$" TG_DIR="$3" awk -F'\t' '
    BEGIN { p = ENVIRON["TG_P"]; g = ENVIRON["TG_G"]; dir = ENVIRON["TG_DIR"]; neg = substr(p, 1, 1) == "!"; if (neg) p = substr(p, 2) }
    dir == "test" && $2 ~ p && $1 !~ g { print "  " $2 " is in group " $1 }
    dir == "group" && $1 ~ g && (neg ? $2 ~ p : $2 !~ p) { print "  " $2 " is in group " $1 }' "$4"
}

# tg_methods <file>: the distinct test methods of a list of test names (theory arguments removed).
tg_methods() { sed -e 's/(.*$//' "$1" | sort -u; }

# check_test_groups <out> <solution> <group table file>: lists every test (not the timing budgets) and
# every group's tests (into <out>/groups/<name>.txt), then checks: every group selects a test, the groups
# are every test exactly once, and every test is in the group meant for it. Needs list_tests
# (build/list-tests.sh). Ends 0 when all hold, 1 with what is wrong, 3 when a listing is broken.
check_test_groups() {
  local out="$1" solution="$2" table="$3" name lane project filter bad=0 rule pattern groups
  rm -rf "$out/groups"
  mkdir -p "$out/groups"
  list_tests "$solution" --filter "Load!=Timing" >"$out/tests-all.raw" </dev/null || return 3
  # Sorted as a whole like the groups' list: list_tests sorts within each project and follows the
  # solution's project order, which need not be alphabetical. Sorting keeps duplicates, so "exactly
  # once" is still checked.
  sort "$out/tests-all.raw" >"$out/tests-all.txt"
  : >"$out/tests-groups.raw"
  : >"$out/tests-by-group.txt"
  while IFS='|' read -r name lane project filter; do
    list_tests "$project" --filter "$filter" >"$out/groups/$name.raw" </dev/null || return 3
    sort "$out/groups/$name.raw" >"$out/groups/$name.txt"
    rm -f "$out/groups/$name.raw"
    if [[ ! -s "$out/groups/$name.txt" ]]; then
      echo "Test group $name ($lane, filter '$filter') selects no test: a group that selects nothing would be written 'passed' without running anything."
      bad=1
    fi
    cat "$out/groups/$name.txt" >>"$out/tests-groups.raw"
    sed -e "s/^/$name\t/" "$out/groups/$name.txt" >>"$out/tests-by-group.txt"
  done <"$table"
  sort "$out/tests-groups.raw" >"$out/tests-groups.txt"
  if [[ ! -s "$out/tests-all.txt" ]] || ! diff -q "$out/tests-all.txt" "$out/tests-groups.txt" >/dev/null; then
    echo "The test groups are not every test exactly once ('<' in no group, '>' in a group but not listed, or in more than one):"
    diff "$out/tests-all.txt" "$out/tests-groups.txt" | head -40
    bad=1
  fi
  for rule in "${TG_RULES[@]}"; do
    pattern="${rule%% :: *}"
    groups="${rule#* :: }"
    if ! tg_rule "$pattern" "$groups" test "$out/tests-by-group.txt" >"$out/.rule-misses"; then
      echo "Membership rule '$rule' could not be checked (see above)"
      bad=1
    elif [[ -s "$out/.rule-misses" ]]; then
      echo "Tests outside the group meant for them (rule: tests matching $pattern belong in $groups):"
      head -20 "$out/.rule-misses"
      bad=1
    fi
  done
  for rule in "${TG_GROUP_RULES[@]}"; do
    groups="${rule%% :: *}"
    pattern="${rule#* :: }"
    if ! tg_rule "$pattern" "$groups" group "$out/tests-by-group.txt" >"$out/.rule-misses"; then
      echo "Membership rule '$rule' could not be checked (see above)"
      bad=1
    elif [[ -s "$out/.rule-misses" ]]; then
      echo "Tests in a group not meant for them (rule: groups $groups hold only tests matching $pattern):"
      head -20 "$out/.rule-misses"
      bad=1
    fi
  done
  rm -f "$out/.rule-misses"
  if ((bad)); then return 1; fi
  echo "$(wc -l <"$out/tests-all.txt") tests in $(wc -l <"$table") groups: each test in exactly one group, the group meant for it, and no group empty"
}

# check_group_result <out> <name>: the tests the group's trx files (<out>/trx/<name>_*.trx) hold are the
# tests it listed (<out>/groups/<name>.txt): the same test methods, and at least as many results as
# listed test cases. Ends 0 when they are, 1 with the difference.
check_group_result() {
  local out="$1" name="$2" files ran listed
  shopt -s nullglob
  files=("$out/trx/${name}"_*.trx)
  shopt -u nullglob
  if ((${#files[@]} == 0)); then
    echo "Test group $name left no test results (no $out/trx/${name}_*.trx): it ran no test."
    return 1
  fi
  grep -ho '<UnitTestResult [^>]*testName="[^"]*"' "${files[@]}" |
    sed -e 's/.* testName="//' -e 's/"$//' \
        -e 's/&quot;/"/g' -e "s/&apos;/'/g" -e 's/&lt;/</g' -e 's/&gt;/>/g' -e 's/&amp;/\&/g' >"$out/groups/$name.ran"
  ran="$(wc -l <"$out/groups/$name.ran")"
  listed="$(wc -l <"$out/groups/$name.txt")"
  if ((ran == 0)); then
    echo "Test group $name ran no test (its listing has $listed): its filter, or its run, selects nothing."
    return 1
  fi
  if ! diff -q <(tg_methods "$out/groups/$name.ran") <(tg_methods "$out/groups/$name.txt") >/dev/null || ((ran < listed)); then
    echo "Test group $name did not run the tests it listed ($ran results, $listed listed; '<' ran but not listed, '>' listed but not run):"
    diff <(tg_methods "$out/groups/$name.ran") <(tg_methods "$out/groups/$name.txt") | head -20
    return 1
  fi
  return 0
}

# run_test_groups <out> <solution> <gates project>: the dotnet stage's test run after the build: the
# partition check, the groups (light lanes beside at most ERP_VERIFY_TEST_GROUPS heavy groups at once),
# then the judges, then every group's log. Ends 0 when every group passed and ran what it listed.
run_test_groups() {
  local out="$1" solution="$2" gates="$3"
  local http_shards=4 ni_shards=3
  # Test groups side by side, each in a test process of its own, so each has a PostgreSQL server
  # (Testcontainers) and databases of its own (round 20, owner decision #50). Every test still runs
  # exactly once: the groups partition the tests (checked before anything runs) and each group must run
  # what it listed (checked after it ran).
  #   projects          every test project but the gates
  #   gates-rest        the gate tests that are in none of the groups below
  #   ni-0 .. ni-2      G1 non-interference, one share of the endpoints each (NonInterferenceShards.GateCount,
  #                     round 22); each leaves its result in $ERP_GATE_SHARD_DIR
  #   ni-judge          the verdict on the shares' results, after the three shares are done
  #   listvolume        G1ListVolumeTests
  #   http-0 .. http-3  the G1 HTTP attack, one share of the endpoints each (AttackShard.GateCount);
  #                     each leaves its result in $ERP_GATE_SHARD_DIR
  #   http-judge        the verdict on the shares' results, after the four shares are done
  #   self-http, self-company, self-noninterference
  #                     the three long self-tests of the planted module, each in a process of its
  #                     own: their planted state is static, so in one process they would have to
  #                     take turns (they do, in a plain dotnet test); separate processes keep it apart
  export ERP_GATE_SHARD_DIR="$out/g1-http-shards"
  rm -rf "$ERP_GATE_SHARD_DIR" "$out/verify-work"
  mkdir -p "$ERP_GATE_SHARD_DIR" "$out/verify-work"
  local table="$out/test-groups.txt"
  test_groups "$gates" "$solution" "$http_shards" "$ni_shards" >"$table"

  printf '\n\033[1m== %s\033[0m\n' ".NET: the test groups are every test exactly once, each in the group meant for it"
  local rc=0
  check_test_groups "$out" "$solution" "$table" || rc=$?
  if ((rc == 3)); then
    echo "The test listing is broken (see above); that is not a missing or an extra test."
    return 1
  elif ((rc != 0)); then
    return 1
  fi

  printf '\n\033[1m== %s\033[0m\n' ".NET: unit, integration (Testcontainers PostgreSQL) and gate tests"
  rm -rf "$out/trx"
  # Each group's own processor seconds (user + system of the test processes the group's `dotnet test`
  # waited for) go to $out/cpu-group-<name> (round 21; a report, judged by nothing). (`times` is read in
  # the shell itself: in a command substitution it would see a subshell's children.)
  group_cpu() {
    local f="$out/.times.$BASHPID"
    times >"$f"
    cpu_now="$(tail -1 "$f" | awk '{ split($1, a, /[ms]/); split($2, b, /[ms]/); printf "%.1f", a[1] * 60 + a[2] + b[1] * 60 + b[2] }')"
    rm -f "$f"
  }
  dotnet_test() {
    local name="$1" before status=0
    shift
    group_cpu
    before="$cpu_now"
    # The group's name and the folder its test processes write their work to (Erp.Testing.VerifyWork:
    # requests served and named units, round 29), for build/efficiency.mjs; the name also labels the
    # group's test PostgreSQL server, so the run's own report gives each group its database time.
    ERP_VERIFY_GROUP="$name" ERP_VERIFY_WORK_DIR="$out/verify-work" \
    dotnet test "$@" -c Release --no-build --verbosity quiet \
        --logger "trx;LogFilePrefix=$name" --logger "console;verbosity=normal" --results-directory "$out/trx" \
        >"$out/dotnet-$name.log" 2>&1 || status=$?
    group_cpu
    awk -v a="$before" -v b="$cpu_now" 'BEGIN { printf "%.1f\n", b - a }' >"$out/cpu-group-$name"
    return "$status"
  }
  # A group passes when its `dotnet test` passed and it ran exactly what it listed (a filter that
  # matches nothing exits 0). Why not, at the end of its own log.
  run_group() {
    local name="$1" project="$2" filter="$3"
    if dotnet_test "$name" "$project" --filter "$filter" && check_group_result "$out" "$name" >>"$out/dotnet-$name.log" 2>&1; then
      echo passed >"$out/dotnet-$name.status"
    else
      echo FAILED >"$out/dotnet-$name.status"
    fi
  }
  # At most ERP_VERIFY_TEST_GROUPS heavy groups run at once (round 20, owner decision #51): twelve at
  # once on 16 threads oversubscribe the cores and the counted processor time rose 41 %. A heavy group
  # waiting for a place starts when another heavy group ends. Unset or not a positive number takes the
  # default (documented in ./erp). Round 28 (owner decision #83, the 32-thread machine): 6, so the four
  # HTTP shares, gates-rest and self-http all start at once and the three short groups follow in the
  # places self-http and gates-rest leave; with the two light lanes that is eight test processes at
  # once (load about 26 of 32 expected, against about 15 with 3). 3 is round 25's layout.
  local cap="${ERP_VERIFY_TEST_GROUPS:-6}"
  if ! [[ "$cap" =~ ^[0-9]+$ ]] || ((cap < 1)); then cap=6; fi
  # Round 25 (owner decision #70, C): the processor-light groups (G1ListVolumeTests and the
  # non-interference shares) run from the start in lanes of their own beside the heavy groups. They do
  # not count against the heavy cap (round 25; round 28 raised the cap under #83). ERP_VERIFY_LIGHT_LANES
  # (default 2) lanes, each running its groups one after another; 0 puts them back in the heavy queue.
  local lanes="${ERP_VERIFY_LIGHT_LANES:-2}"
  if ! [[ "$lanes" =~ ^[0-9]+$ ]]; then lanes=2; fi
  echo "heavy test groups at once: $cap; light lanes beside them: $lanes"
  rm -f "$out"/dotnet-*.status
  local light=() heavy=() judges=() spec name lane project filter
  while IFS= read -r spec; do
    IFS='|' read -r name lane project filter <<<"$spec"
    case "$lane" in
      light) light+=("$spec") ;;
      heavy) heavy+=("$spec") ;;
      judge) judges+=("$spec") ;;
      *) echo "Test group $name has no lane ('$lane')"; return 1 ;;
    esac
  done <"$table"
  if ((lanes == 0)); then
    heavy=("${heavy[@]:0:http_shards}" "${light[@]}" "${heavy[@]:http_shards}")
    light=()
  fi
  local names=() pids=() heavy_pids=()
  heavy_running() {
    local n=0 p running
    running=" $(jobs -rp | tr '\n' ' ') "
    for p in "${heavy_pids[@]}"; do
      if [[ "$running" == *" $p "* ]]; then n=$((n + 1)); fi
    done
    echo "$n"
  }
  # Light lanes: lane 0 the longest group alone, the others dealt round robin to the remaining lanes.
  local l g lane_specs lane_pid
  for ((l = 0; l < lanes && l < ${#light[@]}; l++)); do
    lane_specs=()
    if ((lanes == 1)); then
      lane_specs=("${light[@]}")
    elif ((l == 0)); then
      lane_specs=("${light[0]}")
    else
      for ((g = l; g < ${#light[@]}; g += lanes - 1)); do lane_specs+=("${light[$g]}"); done
    fi
    for spec in "${lane_specs[@]}"; do names+=("${spec%%|*}"); done
    (
      for spec in "${lane_specs[@]}"; do
        IFS='|' read -r name lane project filter <<<"$spec"
        run_group "$name" "$project" "$filter"
      done
    ) &
    lane_pid=$!
    for spec in "${lane_specs[@]}"; do pids+=("$lane_pid"); done
  done
  for spec in "${heavy[@]}"; do
    IFS='|' read -r name lane project filter <<<"$spec"
    while (($(heavy_running) >= cap)); do wait -n || true; done
    names+=("$name")
    run_group "$name" "$project" "$filter" &
    pids+=($!)
    heavy_pids+=($!)
  done
  local failed=0 i
  if ((${#names[@]} != ${#light[@]} + ${#heavy[@]})); then
    echo "Only ${#names[@]} of the $((${#light[@]} + ${#heavy[@]})) test groups were started"
    failed=1
  fi
  for i in "${!pids[@]}"; do
    wait "${pids[$i]}" 2>/dev/null || true
    if [[ "$(cat "$out/dotnet-${names[$i]}.status" 2>/dev/null)" == passed ]]; then
      echo "== ${names[$i]}: passed"
    else
      echo "== ${names[$i]}: FAILED"
      failed=1
    fi
  done
  # The verdicts on the shares run when every share has left its result (or failed).
  for spec in "${judges[@]}"; do
    IFS='|' read -r name lane project filter <<<"$spec"
    names+=("$name")
    run_group "$name" "$project" "$filter"
    if [[ "$(cat "$out/dotnet-$name.status" 2>/dev/null)" == passed ]]; then
      echo "== $name: passed"
    else
      echo "== $name: FAILED"
      failed=1
    fi
  done
  # Every group of the table was started and judged (a group dropped from a list would never run).
  if ((${#names[@]} != $(wc -l <"$table"))); then
    echo "Only ${#names[@]} of the $(wc -l <"$table") test groups were run"
    failed=1
  fi
  for name in "${names[@]}"; do
    printf '\n\033[1m-- .NET tests: %s\033[0m\n' "$name"
    cat "$out/dotnet-$name.log"
  done
  return "$failed"
}
