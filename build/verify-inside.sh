#!/usr/bin/env bash
# Runs inside the toolbox container for ./erp verify. /src is the repository (read-only),
# /out collects results. ./erp runs the stages side by side where they do not depend on each other:
#   web     web app (install, type-check, string gate, unit tests, plant self-tests, build) and the
#           comparison harness's unit tests
#   dotnet  .NET restore and build, then every unit, integration and gate test except the timing
#           budgets; the build stays in /work (a volume of this run) for the timing stage
#   timing  the timing budgets at demo volume, alone, after every other stage (same build)
#   e2e     Playwright against the running stack, then the comparison harness's built ours drivers
set -euo pipefail
stage="${1:?stage}"
out=/out
mkdir -p "$out" /work

# Each step's title on the console, and with the second of the stage it began at in steps-<stage>.txt
# (round 28: where a stage's time goes, for the next layout).
step() {
  printf '\n\033[1m== %s\033[0m\n' "$*"
  echo "$SECONDS $*" >>"$out/steps-$stage.txt" 2>/dev/null || true
}

# CPU seconds this stage's container used (cgroup v1 cpuacct, or v2 cpu.stat), written when the
# stage ends, pass or fail. The ratchet's maximum verify.cpuSeconds is judged on their sum, which
# other agents' load changes far less than the wall time. Not counted: the PostgreSQL containers
# the tests start, the verify stack's own containers and the image build (containers of their own).
cpu_seconds() {
  if [[ -r /sys/fs/cgroup/cpuacct/cpuacct.usage ]]; then
    awk '{ printf "%.1f\n", $1 / 1e9 }' /sys/fs/cgroup/cpuacct/cpuacct.usage
  elif [[ -r /sys/fs/cgroup/cpu.stat ]]; then
    awk '$1 == "usage_usec" { printf "%.1f\n", $2 / 1e6 }' /sys/fs/cgroup/cpu.stat
  fi
}
trap 'cpu_seconds >"$out/cpu-$stage" 2>/dev/null || true' EXIT

# wait_for_builds: the web stage's timed tests (vitest has 30 s per test, the comparison harness's
# self-tests measure short intervals) start only when the two build peaks of the run are over: the
# .NET build (the dotnet stage writes $out/dotnet-build.done after it) and the application image
# build with the clean stack's migrations and seed (./erp writes $out/stack-ready after them). A
# stage that ended without writing its marker (it failed) counts as over. Round 24: in the r23 critic's
# run 1 these tests started in the first minutes beside both builds, at load 16 to 23, and
# clientIsolation.test.tsx timed out. Waiting costs no wall time: the dotnet stage is far longer than
# the web stage. No limit is raised and no test skipped: a build that never ends is waited for at most
# 40 minutes, then the tests run anyway (and may fail as they would have).
wait_for_builds() {
  local waited=0
  until { [[ -f "$out/dotnet-build.done" || -f "$out/dotnet.status" ]] && [[ -f "$out/stack-ready" || -f "$out/e2e.status" ]]; } || ((waited >= 2400)); do
    sleep 5
    waited=$((waited + 5))
  done
  echo "builds over after waiting $waited s (load $(cut -d' ' -f1 /proc/loadavg 2>/dev/null || echo ?))"
}

# Networks that re-terminate TLS: ./erp mounts the extra CA certificates here (see ERP_EXTRA_CA_CERTS).
if [[ -s /etc/erp-extra-ca.crt ]]; then
  cat /etc/erp-extra-ca.crt >>/etc/ssl/certs/ca-certificates.crt
  export NODE_EXTRA_CA_CERTS=/etc/erp-extra-ca.crt
fi

copy_sources() {
  step "Copying sources (without build output)"
  tar -C /src -cf - --exclude=bin --exclude=obj --exclude=node_modules --exclude=dist \
      --exclude=test-results --exclude=playwright-report --exclude=.git . | tar -C /work -xf -
}

npm_install() {
  npm ci --no-audit --no-fund --loglevel=error
}

case "$stage" in
  web)
    copy_sources
    step "Web: install, type-check, string gate, unit tests, build"
    cd /work/web
    npm_install
    npm run --silent typecheck
    npm run --silent check
    step "Web: waiting for the .NET build and the image build to end before the timed tests"
    wait_for_builds
    npx vitest run --reporter=default --reporter=json --outputFile="$out/vitest.json"
    step "Comparison harness (gauntlet/compare): install"
    (cd /work/gauntlet/compare && npm_install)

    # Round 28 (owner decision #83): the rest of the stage in three tracks side by side, each one after
    # another inside, each with its own log, printed whole when all three are over. They were one after
    # another (the stage took 5,067 to 5,221 s in p00 r27's alone runs, longer than the dotnet stage the
    # round shortens). Every track works in its own folder or scratch copies: the web plant self-tests
    # and the instrument mutations copy what they change, the harness's unit tests run in its folder.
    # ERP_VERIFY_WEB_TRACKS=1 runs them one after another as before.
    web_track_plants() {
      cd /work/web
      # G1 in the browser: the client isolation gate must catch every planted client-side leak.
      node scripts/plant-self-test.mjs
      # G2 on screen: the identity screens' permission gate must catch every planted action offered
      # without its permission.
      node scripts/identity-plant-self-test.mjs
      # G2 on screen: the same for the tenancy screens (companies, branches, access, workspace).
      node scripts/tenancy-plant-self-test.mjs
      # G2 on screen: the same for the contacts screen (New contact, New person, the form, Archive and Restore).
      node scripts/contacts-plant-self-test.mjs
      # G2 on screen, by keyboard: the record form kernel's and the screens' key sweeps must catch every
      # planted key or keyboard-reached control that writes, or offers an action, without its permission.
      node scripts/forms-plant-self-test.mjs
      # G2 in the command palette: the palette's gate must catch every planted action offered to a
      # user who may not run it (module actions and the screen's own commands).
      node scripts/palette-plant-self-test.mjs
      npm run --silent build

      step "Verify machinery (build/): stopping a verify ends every stage process; the quiet judgement"
      cd /work
      node --test --test-concurrency=1 \
          --test-reporter=spec --test-reporter-destination=stdout \
          --test-reporter=junit --test-reporter-destination="$out/build-junit.xml" \
          build/*.test.mjs
    }
    web_track_harness() {
      step "Comparison harness (gauntlet/compare): unit tests"
      cd /work/gauntlet/compare
      # live-odoo.test.mjs needs the Odoo reference rig; critics run it with `npm run test:live`.
      node --test --test-concurrency=1 \
          --test-reporter=spec --test-reporter-destination=stdout \
          --test-reporter=junit --test-reporter-destination="$out/compare-junit.xml" \
          $(ls test/*.test.mjs | grep -v live-odoo)
    }
    web_track_mutations() {
      # Instrument integrity: every planted fault in the measuring instrument (scripts/mutations.mjs,
      # one defence removed or weakened at a time, in a scratch copy) must fail a self-test.
      step "Comparison harness: instrument mutations (each must be caught)"
      cd /work/gauntlet/compare
      node scripts/mutations.mjs
    }
    tracks=(plants harness mutations)
    if [[ "${ERP_VERIFY_WEB_TRACKS:-3}" == 1 ]]; then
      for track in "${tracks[@]}"; do "web_track_$track"; done
    else
      step "Web: web plant self-tests and build | harness unit tests | instrument mutations, side by side"
      declare -A track_pid=()
      for track in "${tracks[@]}"; do
        ("web_track_$track") >"$out/web-track-$track.log" 2>&1 &
        track_pid[$track]=$!
      done
      failed_tracks=()
      for track in "${tracks[@]}"; do
        if wait "${track_pid[$track]}"; then result=passed; else result=FAILED; failed_tracks+=("$track"); fi
        cat "$out/web-track-$track.log"
        printf '\n\033[1m== web track %s: %s\033[0m\n' "$track" "$result"
      done
      if ((${#failed_tracks[@]} > 0)); then
        echo "web tracks FAILED: ${failed_tracks[*]}"
        exit 1
      fi
    fi
    ;;
  dotnet)
    copy_sources
    step ".NET: restore and build (warnings are errors)"
    cd /work
    dotnet restore Erp.slnx --verbosity quiet
    dotnet build Erp.slnx -c Release --no-restore --verbosity quiet
    touch "$out/dotnet-build.done"

    step ".NET: unit, integration (Testcontainers PostgreSQL) and gate tests"
    # Runtime settings for the test processes only (not the timing stage, which measures the
    # product as it runs in production): idle thread-pool workers block instead of spinning for a
    # processor (the test processes wait mostly on PostgreSQL, and spinning took processor time
    # from the processes doing work), and a 64 MB first GC generation instead of one sized by the
    # processor cache (fewer collections). Measured on the company attack: 240 -> 220 CPU seconds.
    # Tiered PGO off as well: its instrumented tier costs more processor time than it gives back in
    # test processes that each run a few minutes of mostly database-bound work (measured round 8 on
    # G1CompanyIsolationTests and G2AccountTakeoverTests, interleaved runs: 245 and 250 s of user
    # time against 253 and 257 s with it on, about 3 % less).
    export DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0 DOTNET_GCgen0size=0x4000000 DOTNET_TieredPGO=0
    # Password hashes made by the test hosts (seeded users, users and passwords set through the
    # API) cost 10,000 PBKDF2 rounds instead of the production 210,000 (round 9, measured: the four
    # gate processes made 6,700 derivations, the largest single use of their processor time). The
    # test library hands it to its Testing hosts only (ErpAppFactory), and the product honours it
    # only in the Testing environment (Erp.Kernel.Security.PasswordHashing); hosts tests build in
    # other environments, the timing budgets, the demo and every deployment hash with the production
    # cost, and the decoy of an unknown address keeps the production cost.
    export ERP_TEST_PASSWORD_ITERATIONS=10000
    # The test groups, their partition check, their schedule and the check that each ran what it
    # listed: build/test-groups.sh (round 26: one table of groups, read by the check and the schedule).
    source /work/build/list-tests.sh
    source /work/build/test-groups.sh
    run_test_groups "$out" Erp.slnx tests/Erp.Gates.Tests/Erp.Gates.Tests.csproj
    ;;
  timing)
    # Timing budgets at demo volume (tests/Erp.Testing/TimingBudget.cs) are measured alone, after
    # every other stage, so nothing else shares the machine with them. The build is the dotnet
    # stage's (the same /work volume).
    step ".NET: timing budgets at demo volume (alone)"
    cd /work
    dotnet test Erp.slnx -c Release --no-build --verbosity quiet --filter "Load=Timing" \
        --logger "trx" --logger "console;verbosity=normal" --results-directory "$out/trx"
    ;;
  e2e)
    copy_sources
    step "End-to-end: Playwright against ${ERP_BASE_URL}"
    cd /work/tests/e2e
    npm_install
    ERP_E2E_REPORT="$out/e2e.json" npx playwright test

    # Every built ours driver of the comparison harness still does its task on the product as
    # built (round 3: a list change broke a driver and nothing noticed). A health check: the
    # drivers' set-up creates the dataset records the clean stack lacks; counts are not compared.
    step "Comparison harness: built ours drivers against ${ERP_BASE_URL} (health check)"
    # The end-to-end suite's sign-ins of the last minute still count against the product's sign-in
    # limit, and the harness's budget cannot see them (gauntlet/compare/lib/sign-in-limit.mjs). A
    # sign-in inside a measured part cannot wait out a 429 (on a quiet machine the sign-in task's
    # 'returning' variant was refused and timed out), so the window is waited out first.
    echo "waiting 61 s for the end-to-end suite's sign-ins to leave the sign-in limit's window"
    sleep 61
    cd /work/gauntlet/compare
    npm_install
    COMPARE_OURS_URL="$ERP_BASE_URL" node run.mjs --task built --product ours --health --out "$out/ours-health"
    ;;
  *)
    echo "unknown stage $stage" >&2
    exit 2
    ;;
esac
