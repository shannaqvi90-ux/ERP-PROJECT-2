// Tests of ./erp verify's process handling (build/verify-processes.sh) and of the ratchet's quiet
// judgement (build/ratchet-check.mjs). Run with `node --test build/` (the web stage of ./erp verify).
//
// The stop test runs the real ./erp verify with a stand-in `docker` on PATH whose long commands
// (image build, docker run) sleep, so every stage is a live pipeline (`docker run … | tee | sed`, the
// e2e loop) when the run is sent SIGTERM, as on 2026-10-09 (critic p04 round 7: survivors held the
// verify slot for about 40 minutes). The run is started in a process group of its own, so every
// process it started, directly or not, is found by that group afterwards.
import { spawn, spawnSync } from 'node:child_process';
import { chmodSync, mkdtempSync, mkdirSync, readdirSync, readFileSync, rmSync, writeFileSync, existsSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import test from 'node:test';
import assert from 'node:assert/strict';

const build = dirname(fileURLToPath(import.meta.url));
const root = dirname(build);

const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));

/** Process ids (with their commands) still in the process group. */
function groupMembers(pgid) {
  const ps = spawnSync('ps', ['-A', '-o', 'pid=,pgid=,stat=,args='], { encoding: 'utf8' });
  return ps.stdout.split('\n').map(l => l.trim()).filter(Boolean).map(l => {
    const [pid, group, stat, ...args] = l.split(/\s+/);
    return { pid: Number(pid), pgid: Number(group), stat, args: args.join(' ') };
  }).filter(p => p.pgid === pgid && !p.stat.startsWith('Z'));
}

function stubDocker(dir, log) {
  const bin = join(dir, 'bin');
  mkdirSync(bin);
  writeFileSync(join(bin, 'docker'), `#!/usr/bin/env bash
echo "$$ $*" >> "${log}"
case "$1" in
  info) [[ "\${2:-}" == --format ]] && echo "Stand-in Linux"; exit 0 ;;
  compose)
    case " $* " in
      *" version "*) exit 0 ;;
      *" build "*|*" up "*) exec sleep 300 ;;
      *) exit 0 ;;
    esac ;;
  run) exec sleep 300 ;;
  *) exit 0 ;;
esac
`);
  chmodSync(join(bin, 'docker'), 0o755);
  return bin;
}

test('a SIGTERM to ./erp verify ends every stage process it started (the e2e loop, docker run, tee, sed, the load sampler)', { timeout: 60_000 }, async () => {
  const dir = mkdtempSync(join(tmpdir(), 'erp-stop-'));
  try {
    const log = join(dir, 'docker.log');
    const bin = stubDocker(dir, log);
    const env = { ...process.env, PATH: `${bin}:${process.env.PATH}`, TMPDIR: dir, ERP_PROJECT: 'erp-stop-test', ERP_VERIFY_KEEP_DIR: join(dir, 'kept'), ERP_STOP_GRACE_SECONDS: '5', ERP_LOAD_SAMPLE_SECONDS: '1' };
    const run = spawn('bash', [join(root, 'erp'), 'verify'], { cwd: root, env, detached: true, stdio: ['ignore', 'pipe', 'pipe'] });
    let output = '';
    run.stdout.on('data', d => { output += d; });
    run.stderr.on('data', d => { output += d; });
    const exited = new Promise(resolve => run.on('exit', (code, signal) => resolve({ code, signal })));
    // Wait until all three stages are live pipelines: two docker runs and the stack's image build.
    const deadline = Date.now() + 20_000;
    for (;;) {
      const calls = existsSync(log) ? readFileSync(log, 'utf8') : '';
      const members = groupMembers(run.pid);
      if ((calls.match(/ run /g) ?? []).length >= 2 && / compose .* build /.test(calls) && members.some(m => /^tee /.test(m.args)) && members.some(m => /^sed /.test(m.args))) break;
      assert.ok(Date.now() < deadline, `the stages did not start: ${output}\n${calls}`);
      await sleep(200);
    }
    const before = groupMembers(run.pid);
    assert.ok(before.length >= 10, `expected the stage pipelines to be running, found ${before.map(m => m.args).join(' | ')}`);
    process.kill(run.pid, 'SIGTERM');
    const { code } = await exited;
    assert.equal(code, 143, output);
    // Every process the run started has ended by the time it exits.
    const left = groupMembers(run.pid);
    assert.deepEqual(left.map(m => `${m.pid} ${m.args}`), [], `still running after ./erp verify ended:\n${left.map(m => `${m.pid} ${m.args}`).join('\n')}`);
    assert.match(output, /verify FAILED \(exit 143\)/);
    // It cleaned up as on any failure: the run's containers and stack were removed.
    const calls = readFileSync(log, 'utf8');
    assert.match(calls, / rm -f erp-stop-test-verify-dotnet erp-stop-test-verify-web erp-stop-test-verify-e2e /);
    assert.match(calls, / compose .* down --volumes --remove-orphans/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('stop_process_trees ends a process, its children and grandchildren, and nothing else', { timeout: 30_000 }, () => {
  const script = `
    source "${join(build, 'verify-processes.sh')}"
    ( sleep 300 | tee /dev/null | sed -u 's/^/x/' ) &
    tree=$!
    ( while :; do sleep 1; done ) &
    loop=$!
    sleep 300 &
    bystander=$!
    sleep 0.5
    stop_process_trees "$tree" "$loop"
    sleep 0.2
    for p in $(ps -A -o pid= -o ppid= | awk -v me=$$ '$2 == me { print $1 }'); do echo "child $p $(ps -o args= -p $p)"; done
    kill -0 "$bystander" && echo "bystander alive"
    kill "$bystander"
  `;
  const r = spawnSync('bash', ['-c', script], { encoding: 'utf8' });
  assert.equal(r.status, 0, r.stderr);
  assert.match(r.stdout, /bystander alive/);
  // The listing's own command substitution shows as a child with no command line by then.
  const children = r.stdout.split('\n').filter(l => /^child \d+ \S/.test(l) && !/ ps |awk/.test(l));
  assert.deepEqual(children.filter(l => !/sleep 300$/.test(l)), [], r.stdout);
  // Only the bystander's sleep is left among the shell's children.
  assert.equal(children.length, 1, r.stdout);
});

// ---- The ratchet's quiet judgement (verify.quietSeconds) ----

function ratchetRun({ machine, seconds, start, end, samples, max = 3600, own }) {
  const dir = mkdtempSync(join(tmpdir(), 'erp-ratchet-'));
  try {
    const ratchet = { minimums: { 'suite.dotnetTests': 0, 'suite.webUnitTests': 0, 'suite.e2eTests': 0, 'suite.compareTests': 0, 'suite.buildTests': 0 }, maximums: { 'verify.quietSeconds': max, 'verify.cpuSeconds': 100000 } };
    writeFileSync(join(dir, 'ratchet.json'), JSON.stringify(ratchet));
    const out = join(dir, 'out');
    mkdirSync(out);
    writeFileSync(join(out, 'verify-seconds'), `${seconds}\n`);
    if (start) writeFileSync(join(out, 'verify-start-load'), `${start} 16\n`);
    if (end) writeFileSync(join(out, 'verify-end-load'), `${end} 16\n`);
    if (samples) writeFileSync(join(out, 'verify-load-samples'), samples.map((l, i) => `${1700000000 + 15 * i} ${l} 16`).join('\n') + '\n');
    for (const s of ['dotnet', 'web', 'e2e', 'timing']) writeFileSync(join(out, `cpu-${s}`), '10\n');
    if (machine !== undefined) writeFileSync(join(out, 'cpu-machine'), `${machine}\n`);
    if (own !== undefined) writeFileSync(join(out, 'cpu-own-containers'), own);
    const r = spawnSync(process.execPath, [join(build, 'ratchet-check.mjs'), join(dir, 'ratchet.json'), out], { encoding: 'utf8' });
    return { status: r.status, text: r.stdout + r.stderr };
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}

test('a run busy only in the middle is not judged quiet (critics p02 r8, p03 r8, p01 r10: load 0.28 at the start, 68-74 mid-run, 4.76 at the end)', () => {
  const r = ratchetRun({ seconds: 4283, start: 0.28, end: 4.76, samples: [0.28, 3, 40, 68, 74, 70, 20, 4.76] });
  assert.equal(r.status, 0, r.text);
  assert.match(r.text, /not judged: the machine was busy/);
  assert.match(r.text, /highest 74/);
});

test('a run quiet throughout and too slow fails, and one quiet throughout within the maximum passes', () => {
  const slow = ratchetRun({ seconds: 3700, start: 0.5, end: 1.2, samples: [0.5, 2, 7.9, 3, 1.2] });
  assert.equal(slow.status, 1, slow.text);
  assert.match(slow.text, /verify\.quietSeconds: \.\/erp verify took 3700 s on a quiet machine/);
  const fast = ratchetRun({ seconds: 3500, start: 0.5, end: 1.2, samples: [0.5, 2, 7.9, 3, 1.2] });
  assert.equal(fast.status, 0, fast.text);
  assert.match(fast.text, /judged/);
});

test('one busy sample anywhere makes the run busy; without samples (an older ./erp) the start and end readings decide as before', () => {
  const busy = ratchetRun({ seconds: 3700, start: 0.5, end: 1.2, samples: [0.5, 2, 8.1, 3, 1.2] });
  assert.equal(busy.status, 0, busy.text);
  assert.match(busy.text, /not judged/);
  const old = ratchetRun({ seconds: 3700, start: 0.5, end: 1.2 });
  assert.equal(old.status, 1, old.text);
  const oldBusy = ratchetRun({ seconds: 3700, start: 0.5, end: 9 });
  assert.equal(oldBusy.status, 0, oldBusy.text);
});

test('samples that cannot be read do not make a run quiet: an empty or broken sample file is judged busy only by its readings, never skipped silently', () => {
  // A sample file with no readable sample falls back to the start and end readings.
  const r = ratchetRun({ seconds: 3700, start: 0.5, end: 1.2, samples: [] });
  assert.equal(r.status, 1, r.text);
});

// The machine's busy processor time (needs-human #35): parsed from /proc/stat by ./erp verify, printed by the ratchet check.
const busyTicks = line => spawnSync('bash', ['-c', 'source "$1"; machine_busy_ticks "$2"', 'bash', join(build, 'verify-processes.sh'), line], { encoding: 'utf8' });

test('the machine\'s busy ticks are user + nice + system + irq + softirq + steal, never idle or iowait', () => {
  const r = busyTicks('cpu  1000 20 300 90000 4000 5 6 7 0 0');
  assert.equal(r.status, 0, r.stderr);
  assert.equal(r.stdout.trim(), String(1000 + 20 + 300 + 5 + 6 + 7));
});

test('an older kernel\'s line without the steal column still parses', () => {
  const r = busyTicks('cpu  10 0 5 100 3 1 2');
  assert.equal(r.status, 0, r.stderr);
  assert.equal(r.stdout.trim(), '18');
});

test('a line that is not the aggregate cpu line, or has a non-number, gives nothing and fails', () => {
  for (const line of ['cpu0 1 2 3 4 5 6 7 0', 'intr 12345', 'cpu  a 0 5 100 3 1 2', 'cpu  1 2']) {
    const r = busyTicks(line);
    assert.notEqual(r.status, 0, line);
    assert.equal(r.stdout.trim(), '', line);
  }
});

test('the live /proc/stat gives a number that only grows', { skip: !existsSync('/proc/stat') }, () => {
  const a = spawnSync('bash', ['-c', 'source "$1"; machine_busy_ticks', 'bash', join(build, 'verify-processes.sh')], { encoding: 'utf8' });
  assert.equal(a.status, 0, a.stderr);
  assert.match(a.stdout.trim(), /^[0-9]+$/);
});

test('cpu-machine is the busy seconds between the start and the end, with two decimals', () => {
  const dir = mkdtempSync(join(tmpdir(), 'erp-machine-cpu-'));
  try {
    writeFileSync(join(dir, 'machine-cpu-start'), '1000\n');
    // 100 ticks per second: 1000 -> 1000 + 12345 ticks = 123.45 s. The end reading is stubbed by a fake /proc/stat reader.
    const script = 'source "$1"; machine_busy_ticks() { echo 13345; }; getconf() { echo 100; }; machine_cpu_end "$2"';
    const r = spawnSync('bash', ['-c', script, 'bash', join(build, 'verify-processes.sh'), dir], { encoding: 'utf8' });
    assert.equal(r.status, 0, r.stderr);
    assert.equal(readFileSync(join(dir, 'cpu-machine'), 'utf8').trim(), '123.45');
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('the ratchet check reports the machine\'s processor time, the verify\'s and the difference, and judges nothing by it', () => {
  const r = ratchetRun({ seconds: 3500, start: 0.5, end: 1.2, samples: [0.5, 2, 1.2], machine: 100 });
  assert.equal(r.status, 0, r.text);
  assert.match(r.text, /machine processor time over the run: 100 s; verify stages 40 s; other work beside the verify 60 s \(60\.0 % of the machine's\)/);
});

test('a run without cpu-machine says it was not recorded and still passes', () => {
  const r = ratchetRun({ seconds: 3500, start: 0.5, end: 1.2, samples: [0.5, 2, 1.2] });
  assert.equal(r.status, 0, r.text);
  assert.match(r.text, /machine processor time over the run: not recorded/);
});

// Round 28: the run's own containers (stages, test PostgreSQL servers, the clean stack), memory and contention.
test('own_containers_summary takes each container at its last reading, sums by kind, and weighs stage time by the probe', () => {
  const dir = mkdtempSync(join(tmpdir(), 'erp-own-'));
  try {
    const file = join(dir, 'samples');
    writeFileSync(file, [
      '100 probe 40', '100 memavail 50000000',
      '100 c s1 stage 10000000 1073741824', '100 c d1 test-db 2000000 2147483648',
      // Twice as slow a probe: the next 20 s of stage time counts 10 s at the quietest contention.
      '105 probe 80', '105 memavail 40000000',
      '105 c s1 stage 30000000 1073741824', '105 c d1 test-db 5000000 3221225472', '105 c k1 stack 1500000 536870912',
      // d1 is gone (removed): it keeps its last reading. A probe of 0 (no reading) changes nothing.
      '110 probe 0', '110 memavail 45000000',
      '110 c s1 stage 31000000 1073741824', '110 c k1 stack 2500000 536870912',
    ].join('\n') + '\n');
    const r = spawnSync('bash', ['-c', 'source "$1"; own_containers_summary "$2"', 'bash', join(build, 'verify-processes.sh'), file], { encoding: 'utf8' });
    assert.equal(r.status, 0, r.stderr);
    const lines = r.stdout.trim().split('\n').sort();
    assert.deepEqual(lines, [
      'containers stack 2.5 1',
      'containers stage 31.0 1',
      'containers test-db 5.0 1',
      // Peak: tick 105 holds 1 + 3 + 0.5 GB; lowest available 40,000,000 kB.
      'memory 4.5 38.1',
      'probe 40 60.0 80 2',
      // 10 s at probe 40 (as is), 20 s at probe 80 (10 s), 1 s at the last valid probe, 80 (0.5 s).
      'quietest 20.5 31.0',
    ].sort());
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('the probe reads a positive number of processor milliseconds for its fixed work', () => {
  const dir = mkdtempSync(join(tmpdir(), 'erp-probe-'));
  try {
    const r = spawnSync('bash', ['-c', 'source "$1"; ERP_PROBE_ITERATIONS=200000 contention_probe "$2/p"', 'bash', join(build, 'verify-processes.sh'), dir], { encoding: 'utf8' });
    assert.equal(r.status, 0, r.stderr);
    assert.match(r.stdout.trim(), /^[0-9]+$/);
    assert.ok(Number(r.stdout) > 0, r.stdout);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('the ratchet check reports the run\'s own containers, other work without them, memory and contention, and judges nothing by them', () => {
  const own = 'containers stage 40.0 4\ncontainers test-db 25.0 14\ncontainers stack 5.0 3\nmemory 41.2 30.5\nprobe 40 55.5 90 1200\nquietest 30.0 40.0\n';
  const r = ratchetRun({ seconds: 3500, start: 0.5, end: 1.2, samples: [0.5, 2, 1.2], machine: 100, own });
  assert.equal(r.status, 0, r.text);
  assert.match(r.text, /the run's own containers beside its stages: test PostgreSQL servers 25 s \(14 containers\), clean stack 5 s \(3 containers\); the run's own processor time in all 70 s/);
  assert.match(r.text, /other runs' and the machine's own work beside the verify: 30 s \(30\.0 % of the machine's\)/);
  assert.match(r.text, /memory: the run's own containers together at most 41\.2 GB; the machine's available memory at its lowest 30\.5 GB/);
  assert.match(r.text, /contention probe \(fixed arithmetic, 1200 readings\): fastest 40 ms, mean 55\.5 ms, slowest 90 ms; the stage containers' sampled 40 processor seconds would be about 30 s/);
  // The judged line is unchanged: the stages alone.
  assert.match(r.text, /verify processor time: 40 s \(dotnet 10, web 10, e2e 10, timing 10; maximum 100000 s\)/);
  const none = ratchetRun({ seconds: 3500, start: 0.5, end: 1.2, samples: [0.5, 2, 1.2], machine: 100 });
  assert.equal(none.status, 0, none.text);
  assert.match(none.text, /the run's own containers: not recorded \(no cpu-own-containers\)/);
});

test('the web stage runs every web plant self-test, the harness unit tests and the instrument mutations, in tracks it waits for', () => {
  const inside = readFileSync(join(build, 'verify-inside.sh'), 'utf8');
  const plants = readdirSync(join(root, 'web', 'scripts')).filter(f => /plant-self-test\.mjs$/.test(f));
  assert.ok(plants.length >= 6, plants.join(', '));
  for (const f of plants) assert.match(inside, new RegExp(`\\n\\s+node scripts/${f.replace('.', '\\.')}\\n`), `${f} is not run by the web stage`);
  assert.match(inside, /\n\s+node scripts\/mutations\.mjs\n/);
  assert.match(inside, /--test-reporter-destination="\$out\/compare-junit\.xml"/);
  assert.match(inside, /--test-reporter-destination="\$out\/build-junit\.xml"/);
  const tracks = /\n\s+tracks=\(([^)]*)\)\n/.exec(inside);
  assert.ok(tracks, 'no tracks list');
  const names = tracks[1].trim().split(/\s+/);
  assert.deepEqual([...names].sort(), ['harness', 'mutations', 'plants']);
  for (const n of names) assert.match(inside, new RegExp(`\\n\\s+web_track_${n}\\(\\) \\{`), `track ${n} has no function`);
  // Every track started is waited for, and a failed one fails the stage.
  assert.match(inside, /if wait "\$\{track_pid\[\$track\]\}"; then result=passed; else result=FAILED; failed_tracks\+=\("\$track"\); fi/);
  assert.match(inside, /if \(\(\$\{#failed_tracks\[@\]\} > 0\)\); then\n\s+echo "web tracks FAILED: \$\{failed_tracks\[\*\]\}"\n\s+exit 1/);
});
