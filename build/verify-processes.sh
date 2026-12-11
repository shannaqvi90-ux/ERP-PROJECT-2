# Process handling for ./erp verify (sourced by ./erp; tested by build/verify-processes.test.mjs).
#
# A verify stage is a background subshell running a pipeline (`docker run … | tee … | sed …`), and
# the end-to-end stage a loop that waits for the .NET stage. Killing the subshell alone leaves its
# pipeline running: on 2026-10-09 a SIGTERM to ./erp verify left the e2e loop, tee and sed alive,
# holding the verify slot's file descriptor for about 40 minutes (critic p04 round 7). These
# functions end a stage with everything it started, by process id only: every process they signal
# descends from a process id this run started itself, never one matched by name.

# process_tree <pid>: the process and every process descended from it, parents before children.
process_tree() {
  ps -A -o pid= -o ppid= 2>/dev/null | awk -v root="$1" '
    { children[$2] = children[$2] " " $1; seen[$1] = 1 }
    END {
      if (!(root in seen)) exit
      queue[1] = root; head = 1; tail = 1
      while (head <= tail) {
        pid = queue[head++]; print pid
        n = split(children[pid], kids, " ")
        for (i = 1; i <= n; i++) if (kids[i] != "") queue[++tail] = kids[i]
      }
    }'
}

# stop_process_trees <pid...>: ends each process and all it started. The trees are frozen first
# (SIGSTOP, so no process starts another while they are being ended), collected again (anything
# started in between), then sent SIGTERM and let go (SIGCONT); whatever is still there after
# ERP_STOP_GRACE_SECONDS (default 10) gets SIGKILL.
stop_process_trees() {
  local all=() pid round
  for round in 1 2; do
    all=()
    for pid in "$@"; do
      [[ -n "$pid" ]] || continue
      # shellcheck disable=SC2207
      all+=($(process_tree "$pid"))
    done
    ((${#all[@]} > 0)) || return 0
    kill -STOP "${all[@]}" 2>/dev/null || true
  done
  kill -TERM "${all[@]}" 2>/dev/null || true
  kill -CONT "${all[@]}" 2>/dev/null || true
  local grace="${ERP_STOP_GRACE_SECONDS:-10}" waited=0 alive
  while :; do
    alive=()
    for pid in "${all[@]}"; do
      # A zombie (ended, not yet reaped) counts as ended.
      if kill -0 "$pid" 2>/dev/null && [[ "$(ps -o stat= -p "$pid" 2>/dev/null)" != Z* ]]; then alive+=("$pid"); fi
    done
    ((${#alive[@]} == 0)) && return 0
    ((waited >= grace * 5)) && break
    sleep 0.2
    waited=$((waited + 1))
  done
  kill -KILL "${alive[@]}" 2>/dev/null || true
}

# sample_load <file> <seconds>: appends "<unix time> <one-minute load average> <CPUs>" to the file
# every <seconds> until it is ended (./erp verify ends it with the stages). The ratchet judges the
# wall time only when every sample of the run was quiet (build/ratchet-check.mjs).
sample_load() {
  local file="$1" every="$2" cpus
  cpus="$(getconf _NPROCESSORS_ONLN 2>/dev/null || echo 0)"
  [[ -r /proc/loadavg ]] || return 0
  while :; do
    echo "$(date +%s) $(cut -d' ' -f1 /proc/loadavg) $cpus" >>"$file"
    sleep "$every"
  done
}

# machine_busy_ticks [<cpu line>]: the whole machine's busy processor time in clock ticks from the
# aggregate "cpu" line of /proc/stat (or the line given): user + nice + system + irq + softirq +
# steal. Idle and iowait are not busy; guest time is already inside user. WSL2 distributions and
# Docker Desktop's containers share one kernel, so this covers every process on the machine, the
# verify's own and any other work beside it. Prints nothing and returns 1 when the line is not one.
machine_busy_ticks() {
  local line="${1:-}" key user nice system idle iowait irq softirq steal rest
  if [[ -z "$line" ]]; then
    [[ -r /proc/stat ]] || return 1
    IFS= read -r line </proc/stat || return 1
  fi
  read -r key user nice system idle iowait irq softirq steal rest <<<"$line"
  [[ "$key" == cpu ]] || return 1
  local field
  for field in "$user" "$nice" "$system" "$idle" "$iowait" "$irq" "$softirq"; do
    [[ "$field" =~ ^[0-9]+$ ]] || return 1
  done
  [[ "${steal:-0}" =~ ^[0-9]+$ ]] || steal=0
  echo $((user + nice + system + irq + softirq + steal))
}

# machine_cpu_start <out-dir>: records the machine's busy ticks at the start of a verify.
machine_cpu_start() {
  local ticks
  ticks="$(machine_busy_ticks)" || return 0
  echo "$ticks" >"$1/machine-cpu-start"
}

# machine_cpu_end <out-dir>: writes cpu-machine, the processor seconds the whole machine was busy
# between machine_cpu_start and now (two decimals), beside the cpu-<stage> files. Report only: the
# ratchet check prints it and judges nothing by it.
machine_cpu_end() {
  local out="$1" start ticks hz delta
  [[ -r "$out/machine-cpu-start" ]] || return 0
  start="$(<"$out/machine-cpu-start")"
  ticks="$(machine_busy_ticks)" || return 0
  hz="$(getconf CLK_TCK 2>/dev/null || echo 100)"
  ((hz > 0 && ticks >= start)) || return 0
  delta=$((ticks - start))
  printf '%d.%02d\n' $((delta / hz)) $(((delta % hz) * 100 / hz)) >"$out/cpu-machine"
}

# --- The run's own containers (round 28, owner decision #83, the lead's item 2) ---
#
# The stages' processor time (cpu-<stage>, judged by the ratchet) is read from each stage container's own
# cgroup, so other work on the machine never adds to it. What it leaves out is the run's other own
# containers: the test PostgreSQL servers the dotnet and timing stages start (Testcontainers) and the
# clean stack (application, database, worker, seed runs). Those are about as much processor time again,
# which the ratchet check used to report as "other work beside the verify". The sampler below finds them
# by their labels (erp.verify.run=<run> on the stage and test-database containers, set by ./erp and
# tests/Erp.Testing/TestDatabaseServer.cs; com.docker.compose.project=<run> on the stack's) and reads their
# cgroups every few seconds, with the machine's available memory and a contention probe. A report only:
# nothing passes or fails by it.

# container_cgroup_dir <full container id>: the container's cgroup directory on this host (cgroup v2, the
# systemd or the cgroupfs driver). Fails when none is readable (Docker Desktop: another VM's cgroups).
container_cgroup_dir() {
  local d
  for d in "/sys/fs/cgroup/system.slice/docker-$1.scope" "/sys/fs/cgroup/docker/$1"; do
    if [[ -r "$d/cpu.stat" ]]; then
      echo "$d"
      return 0
    fi
  done
  return 1
}

# contention_probe <scratch file>: the processor milliseconds a fixed piece of shell arithmetic
# (ERP_PROBE_ITERATIONS, default 30,000: about 40 ms alone on the 9950X3D) takes now. On a busy machine the
# same work takes more processor time (the other thread of the core, lower clocks, shared caches): the
# probe's time over its fastest of the run says by how much, roughly, at that moment. Both readings are
# `times` of the shell that runs the loop (builtins, no new process), through files.
contention_probe() {
  local i x=1 n="${ERP_PROBE_ITERATIONS:-30000}"
  times >"$1.before"
  for ((i = 0; i < n; i++)); do x=$(((x * 1103515245 + 12345) & 0xffffffff)); done
  times >"$1.after"
  awk 'FNR == 1 { split($1, a, /[ms]/); split($2, b, /[ms]/); t[FILENAME] = (a[1] * 60 + a[2] + b[1] * 60 + b[2]) * 1000 }
       END { printf "%d\n", t[ARGV[2]] - t[ARGV[1]] + 0.5 }' "$1.before" "$1.after"
  rm -f "$1.before" "$1.after"
}

# sample_own_containers <file> <run> <seconds>: appends, every <seconds> until it is ended,
#   "<unix time> probe <ms>"                       the contention probe
#   "<unix time> memavail <kB>"                     the machine's available memory
#   "<unix time> c <id> <kind> <usage µs> <bytes>"  each own container's processor time and memory so far
#   "<unix time> g <id> <group>"                    the test group a container serves (its erp.verify.group
#                                                   label, round 29: each test group's PostgreSQL server)
# The probe runs in this function's own shell (a subshell would start its clock afresh, which is fine too,
# but this keeps one scratch file).
sample_own_containers() {
  local file="$1" run="$2" every="$3" now id kind group dir usage memory scratch
  scratch="$file.times.$BASHPID"
  while :; do
    now="$(date +%s)"
    echo "$now probe $(contention_probe "$scratch")" >>"$file"
    if [[ -r /proc/meminfo ]]; then
      echo "$now memavail $(awk '$1 == "MemAvailable:" { print $2 }' /proc/meminfo)" >>"$file"
    fi
    {
      docker ps --no-trunc --filter "label=erp.verify.run=$run" --format '{{.ID}} {{.Label "erp.verify.kind"}} {{.Label "erp.verify.group"}}' 2>/dev/null
      docker ps --no-trunc --filter "label=com.docker.compose.project=$run" --format '{{.ID}} stack' 2>/dev/null
    } | while read -r id kind group; do
      [[ -n "$id" ]] || continue
      dir="$(container_cgroup_dir "$id")" || continue
      usage="$(awk '$1 == "usage_usec" { print $2 }' "$dir/cpu.stat" 2>/dev/null)"
      memory="$(cat "$dir/memory.current" 2>/dev/null || echo 0)"
      [[ "$usage" =~ ^[0-9]+$ ]] || continue
      echo "$now c $id ${kind:-other} $usage ${memory:-0}" >>"$file"
      [[ -z "$group" ]] || echo "$now g $id $group" >>"$file"
    done
    sleep "$every"
  done
}

# own_containers_summary <file>: the samples summed up, one fact per line:
#   "containers <kind> <processor seconds> <how many>"   per kind (stage, test-db, stack), each container at
#                                                        its last reading (what it used after it is lost)
#   "memory <peak GB of the own containers together> <lowest GB available on the machine>"
#   "probe <fastest ms> <mean ms> <slowest ms> <readings>"
#   "quietest <stage seconds at the fastest probe's contention> <stage seconds sampled>"
#   "group-db <group> <processor seconds> <how many>"    each test group's PostgreSQL servers (round 29)
# The last line weighs each interval's stage processor time by the fastest probe over that interval's
# probe: what the stages would have counted had the whole run been as uncontended as its quietest moment
# (a rough figure: the probe is plain arithmetic, the tests' work leans on caches more).
own_containers_summary() {
  awk '
    $2 == "probe" && $3 > 0 { probe = $3; n++; sum += $3; if (min == "" || $3 < min) min = $3; if ($3 > max) max = $3; next }
    $2 == "memavail" { if (avail == "" || $3 < avail) avail = $3; next }
    $2 == "g" { group[$3] = $4; next }
    $2 == "c" {
      id = $3; kind[id] = $4; delta = $5 - last[id]; last[id] = $5
      if ($1 != tick) { if (tickmem > peak) peak = tickmem; tick = $1; tickmem = 0 }
      tickmem += $6
      if ($4 == "stage" && delta > 0) { sampled += delta; if (probe > 0) weighted += delta / probe; else unweighted += delta }
    }
    END {
      if (tickmem > peak) peak = tickmem
      for (id in last) {
        seconds[kind[id]] += last[id] / 1e6; count[kind[id]]++
        if (kind[id] == "test-db" && (id in group)) { gseconds[group[id]] += last[id] / 1e6; gcount[group[id]]++ }
      }
      for (g in gseconds) printf "group-db %s %.1f %d\n", g, gseconds[g], gcount[g]
      for (k in seconds) printf "containers %s %.1f %d\n", k, seconds[k], count[k]
      printf "memory %.1f %.1f\n", peak / 1073741824, (avail == "" ? -1 : avail / 1048576)
      if (n > 0) {
        printf "probe %d %.1f %d %d\n", min, sum / n, max, n
        printf "quietest %.1f %.1f\n", (weighted * min + unweighted) / 1e6, sampled / 1e6
      }
    }' "$1"
}
