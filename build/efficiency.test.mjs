// Tests of the verify's efficiency lines (build/efficiency.mjs, round 29, owner decision #86) and of how
// the ratchet check judges them and a report-only maximum. Run with `node --test build/` (the web stage of
// ./erp verify).
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import test from 'node:test';
import assert from 'node:assert/strict';
import { efficiencyLines, judgeEfficiency, otherGateGroups } from './efficiency.mjs';

const build = dirname(fileURLToPath(import.meta.url));
const root = dirname(build);

/** A kept folder as ./erp verify leaves it: groups' processor time, the shares' result files, the test
 *  hosts' work files, the stages' processor time and the module-test listing. */
function keptFolder(dir, { httpRequests = [100_000, 100_000, 100_000, 100_000], victim = [100_000, 100_000, 100_000, 100_000], httpSeconds = [700, 700, 700, 700],
  niRequests = [10_000, 10_000, 10_000], niSeconds = [50, 50, 50], work = true, shardFiles = true } = {}) {
  const out = join(dir, 'out');
  mkdirSync(join(out, 'g1-http-shards'), { recursive: true });
  mkdirSync(join(out, 'verify-work'), { recursive: true });
  mkdirSync(join(out, 'groups'), { recursive: true });
  const cpu = (name, s) => writeFileSync(join(out, `cpu-group-${name}`), `${s}\n`);
  httpSeconds.forEach((s, k) => {
    cpu(`http-${k}`, s);
    if (shardFiles) {
      writeFileSync(join(out, 'g1-http-shards', `g1-http-attack-shard-${k}-of-4.json`), JSON.stringify({
        Index: k, Count: 4, Counters: { Requests: httpRequests[k], VictimRequests: victim[k], EndpointsAttacked: 10 }, Lists: { AllEndpointKeys: Array.from({ length: 40 }, (_, i) => `e${i}`) },
      }));
    }
  });
  cpu('http-judge', 20);
  niSeconds.forEach((s, k) => {
    cpu(`ni-${k}`, s);
    if (shardFiles) writeFileSync(join(out, 'g1-http-shards', `g1-noninterference-shard-${k}-of-3.json`), JSON.stringify({ Requests: niRequests[k], ShareIndex: k }));
  });
  cpu('ni-judge', 0);
  cpu('gates-rest', 600);
  cpu('self-http', 300);
  cpu('listvolume', 600);
  cpu('self-company', 450);
  cpu('self-noninterference', 150);
  cpu('projects', 100);
  if (work) {
    // gates-rest ran in two test processes (their counts add up); self-http in one.
    writeFileSync(join(out, 'verify-work', 'work-gates-rest-11.json'), JSON.stringify({ group: 'gates-rest', processId: 11, requests: 150_000, units: { 'g2.grantMatrixCells': 20_000 } }));
    writeFileSync(join(out, 'verify-work', 'work-gates-rest-12.json'), JSON.stringify({ group: 'gates-rest', processId: 12, requests: 50_000, units: { 'g2.grantMatrixCells': 4_000, 'g2.denyMatrixCells': 400 } }));
    writeFileSync(join(out, 'verify-work', 'work-self-http-13.json'), JSON.stringify({ group: 'self-http', processId: 13, requests: 60_000, units: {} }));
    // A file half written (the scratch name) is never read.
    writeFileSync(join(out, 'verify-work', 'work-self-http-13.json.writing'), '{"group":"self-http","requests":99999');
  }
  const groupsTotal = httpSeconds.reduce((a, b) => a + b, 0) + 20 + niSeconds.reduce((a, b) => a + b, 0) + 600 + 300 + 600 + 450 + 150 + 100;
  // The .NET stage: every group plus 900 s of build, listing and module test hosts outside the groups'
  // own count (the module tests' MSBuild nodes are not the group's children).
  writeFileSync(join(out, 'cpu-dotnet'), `${groupsTotal + 900}\n`);
  writeFileSync(join(out, 'groups', 'projects.txt'), Array.from({ length: 1000 }, (_, i) => `Erp.Modules.X.Tests.T.M${i}`).join('\n') + '\n');
  writeFileSync(join(out, 'cpu-web'), '3000\n');
  writeFileSync(join(out, 'cpu-e2e'), '1000\n');
  writeFileSync(join(out, 'cpu-timing'), '110\n');
  return out;
}

const counts = { web: { passed: 900 }, compare: { passed: 513 }, build: { passed: 87 }, e2e: { passed: 200 } };
const byKey = (lines) => Object.fromEntries(lines.map(l => [l.key, l]));

test('each line divides its part\'s own processor time by the work that part did', () => {
  const dir = mkdtempSync(join(tmpdir(), 'erp-eff-'));
  try {
    const { lines, report } = efficiencyLines(keptFolder(dir), counts);
    const l = byKey(lines);
    // (4 x 700 + 20) s over 800,000 requests sent.
    assert.equal(l.g1HttpMsPerRequest.value.toFixed(4), (2820 * 1000 / 800_000).toFixed(4));
    assert.equal(l.g1NonInterferenceMsPerRequest.value, 150 * 1000 / 30_000);
    // Two processes' requests added: 200,000.
    assert.equal(l.gatesRestMsPerRequest.value, 600 * 1000 / 200_000);
    assert.equal(l.selfHttpMsPerRequest.value, 300 * 1000 / 60_000);
    assert.equal(l.gateOtherGroupsSeconds.value, 600 + 450 + 150);
    // The 900 s outside the gate groups plus the projects group's own 100 s, over 1,000 listed tests.
    assert.equal(l.dotnetBuildAndModuleTestsSecondsPerTest.value.toFixed(6), (1000 / 1000).toFixed(6));
    assert.equal(l.webSecondsPerTest.value, 3000 / 1500);
    assert.equal(l.e2eSecondsPerTest.value, 1000 / 200);
    assert.equal(l.timingSeconds.value, 110);
    assert.ok(report.some(r => /g2\.grantMatrixCells: 24000; gates-rest 25\.0 ms per cell/.test(r)), report.join('\n'));
    assert.ok(report.some(r => /G1 HTTP shares, ms per request: http-0 3\.500, http-1 3\.500/.test(r)), report.join('\n'));
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('twice the endpoints at the same cost per request leave the request lines where they were (size is not judged)', () => {
  const dir1 = mkdtempSync(join(tmpdir(), 'erp-eff-'));
  const dir2 = mkdtempSync(join(tmpdir(), 'erp-eff-'));
  try {
    const small = byKey(efficiencyLines(keptFolder(dir1, { httpSeconds: [800, 800, 800, 800] }), counts).lines);
    const big = byKey(efficiencyLines(keptFolder(dir2, { httpSeconds: [1600, 1600, 1600, 1600], httpRequests: [200_000, 200_000, 200_000, 200_000], victim: [200_000, 200_000, 200_000, 200_000] }), counts).lines);
    // The judge's fixed 20 s is spread over more requests: the bigger run is, if anything, cheaper.
    assert.ok(big.g1HttpMsPerRequest.value <= small.g1HttpMsPerRequest.value, `${big.g1HttpMsPerRequest.value} > ${small.g1HttpMsPerRequest.value}`);
    assert.ok(Math.abs(big.g1HttpMsPerRequest.value - 4) < 0.05, String(big.g1HttpMsPerRequest.value));
  } finally {
    rmSync(dir1, { recursive: true, force: true });
    rmSync(dir2, { recursive: true, force: true });
  }
});

test('a line with a maximum is judged: over it fails, under it passes; without one it is report only', () => {
  const dir = mkdtempSync(join(tmpdir(), 'erp-eff-'));
  try {
    const out = keptFolder(dir);
    const under = judgeEfficiency({ maximums: { 'verify.efficiency.g1HttpMsPerRequest': 4, 'verify.efficiency.webSecondsPerTest': 2.5 } }, out, counts);
    assert.deepEqual(under.problems, []);
    assert.ok(under.printed.some(p => /g1HttpMsPerRequest\s+3\.525 ms .*judged, maximum 4/.test(p)), under.printed.join('\n'));
    assert.ok(under.printed.some(p => /gatesRestMsPerRequest\s+3\.000 ms .*report only, no maximum set/.test(p)), under.printed.join('\n'));
    const over = judgeEfficiency({ maximums: { 'verify.efficiency.g1HttpMsPerRequest': 3.5, 'verify.efficiency.timingSeconds': 100 } }, out, counts);
    assert.equal(over.problems.length, 2, over.problems.join('\n'));
    assert.match(over.problems[0], /verify\.efficiency\.g1HttpMsPerRequest: 3\.525 ms, maximum 3\.5/);
    assert.match(over.problems[1], /verify\.efficiency\.timingSeconds: 110 s, maximum 100/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('a judged line that could not be measured fails (blind), a report-only one is only said to be unmeasured', () => {
  const dir = mkdtempSync(join(tmpdir(), 'erp-eff-'));
  try {
    const out = keptFolder(dir, { work: false, shardFiles: false });
    const report = judgeEfficiency({ maximums: {} }, out, counts);
    assert.deepEqual(report.problems, []);
    assert.ok(report.printed.some(p => /gatesRestMsPerRequest\s+not measured; report only.*no work file from gates-rest/.test(p)), report.printed.join('\n'));
    const judged = judgeEfficiency({ maximums: { 'verify.efficiency.gatesRestMsPerRequest': 5, 'verify.efficiency.g1HttpMsPerRequest': 5, 'verify.efficiency.g1NonInterferenceMsPerRequest': 9 } }, out, counts);
    assert.equal(judged.problems.length, 3, judged.problems.join('\n'));
    for (const p of judged.problems) assert.match(p, /not measured .*blind/);
    assert.match(judged.problems.join('\n'), /4 HTTP share groups but 0 share result files/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('a maximum named for a line that does not exist is refused (it would judge nothing)', () => {
  const dir = mkdtempSync(join(tmpdir(), 'erp-eff-'));
  try {
    const r = judgeEfficiency({ maximums: { 'verify.efficiency.g1HttpMsPerRequst': 4 } }, keptFolder(dir), counts);
    assert.equal(r.problems.length, 1);
    assert.match(r.problems[0], /verify\.efficiency\.g1HttpMsPerRequst: no such efficiency line/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('a share whose result file lacks its counts makes the HTTP line unmeasured, never a smaller figure', () => {
  const dir = mkdtempSync(join(tmpdir(), 'erp-eff-'));
  try {
    const out = keptFolder(dir);
    writeFileSync(join(out, 'g1-http-shards', 'g1-http-attack-shard-2-of-4.json'), JSON.stringify({ Index: 2, Count: 4, Counters: {} }));
    const l = byKey(efficiencyLines(out, counts).lines);
    assert.equal(l.g1HttpMsPerRequest.value, undefined);
    assert.match(l.g1HttpMsPerRequest.why, /share 2 has no request counts/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('a gate group added later is judged with the other gate groups, never left out of every line', () => {
  assert.deepEqual(otherGateGroups({ 'http-0': 1, 'http-judge': 1, 'ni-0': 1, 'ni-judge': 1, 'gates-rest': 1, 'self-http': 1, projects: 1, listvolume: 1, 'self-company': 1, 'g9-new': 1 }),
    ['g9-new', 'listvolume', 'self-company']);
});

test('each group\'s test PostgreSQL time from the run\'s own report is printed beside the lines (report only)', () => {
  const dir = mkdtempSync(join(tmpdir(), 'erp-eff-'));
  try {
    const out = keptFolder(dir);
    writeFileSync(join(out, 'cpu-own-containers'), 'containers test-db 900.0 3\ngroup-db gates-rest 500.0 1\ngroup-db http-0 400.0 1\n');
    const { report } = efficiencyLines(out, counts);
    assert.ok(report.some(r => r === 'test PostgreSQL processor time by group (report only): gates-rest 500 s, http-0 400 s'), report.join('\n'));
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

// ---- The ratchet check: efficiency judged, and a maximum made report only by an owner decision ----

function ratchetCheck(ratchet, out) {
  const file = join(dirname(out), 'ratchet.json');
  writeFileSync(file, JSON.stringify(ratchet));
  writeFileSync(join(out, 'verify-seconds'), '4000\n');
  const r = spawnSync(process.execPath, [join(build, 'ratchet-check.mjs'), file, out], { encoding: 'utf8' });
  return { status: r.status, text: r.stdout + r.stderr };
}

const suiteMinimums = { 'suite.dotnetTests': 0, 'suite.webUnitTests': 0, 'suite.e2eTests': 0, 'suite.compareTests': 0, 'suite.buildTests': 0 };

test('the ratchet check prints the efficiency lines and fails a judged one over its maximum', () => {
  const dir = mkdtempSync(join(tmpdir(), 'erp-eff-'));
  try {
    const out = keptFolder(dir);
    const pass = ratchetCheck({ minimums: suiteMinimums, maximums: { 'verify.quietSeconds': 100000, 'verify.cpuSeconds': 100000, 'verify.efficiency.g1HttpMsPerRequest': 4 } }, out);
    assert.equal(pass.status, 0, pass.text);
    assert.match(pass.text, /Efficiency \(owner decision #86/);
    assert.match(pass.text, /g1HttpMsPerRequest\s+3\.525 ms/);
    const fail = ratchetCheck({ minimums: suiteMinimums, maximums: { 'verify.quietSeconds': 100000, 'verify.cpuSeconds': 100000, 'verify.efficiency.g1HttpMsPerRequest': 3 } }, out);
    assert.equal(fail.status, 1, fail.text);
    assert.match(fail.text, /Ratchet check FAILED:[\s\S]*verify\.efficiency\.g1HttpMsPerRequest: 3\.525 ms, maximum 3/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('verify.cpuSeconds judges as before unless reportOnly names it with an owner decision; it is printed either way', () => {
  const dir = mkdtempSync(join(tmpdir(), 'erp-eff-'));
  try {
    const out = keptFolder(dir);
    const maximums = { 'verify.quietSeconds': 100000, 'verify.cpuSeconds': 1000 };
    const judged = ratchetCheck({ minimums: suiteMinimums, maximums }, out);
    assert.equal(judged.status, 1, judged.text);
    assert.match(judged.text, /verify\.cpuSeconds: the verify stages used \d+ processor seconds, maximum 1000/);
    const reportOnly = ratchetCheck({ minimums: suiteMinimums, maximums, reportOnly: { 'verify.cpuSeconds': 'owner decision #86: efficiency judges, size is reported' } }, out);
    assert.equal(reportOnly.status, 0, reportOnly.text);
    assert.match(reportOnly.text, /verify processor time: \d+ s \(.*maximum 1000 s; report only: owner decision #86/);
    // Without a decision named, or for a key that is no maximum, the file is refused.
    const unnamed = ratchetCheck({ minimums: suiteMinimums, maximums, reportOnly: { 'verify.cpuSeconds': 'too slow lately' } }, out);
    assert.equal(unnamed.status, 1, unnamed.text);
    assert.match(unnamed.text, /reportOnly verify\.cpuSeconds: the reason must name the owner decision/);
    const stray = ratchetCheck({ minimums: suiteMinimums, maximums: { ...maximums, 'verify.cpuSeconds': 100000 }, reportOnly: { 'verify.nothing': 'owner decision #86' } }, out);
    assert.equal(stray.status, 1, stray.text);
    assert.match(stray.text, /reportOnly names verify\.nothing, which is no maximum/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('the committed ratchet file sets no efficiency maximum of a builder\'s own, and every line it names exists', () => {
  // The starting values are the lead's and the owner's (round 29's notes propose them); whatever is set
  // must name a line this check computes.
  const ratchet = JSON.parse(readFileSync(join(root, 'gauntlet', 'ratchet.json'), 'utf8'));
  const dir = mkdtempSync(join(tmpdir(), 'erp-eff-'));
  try {
    const r = judgeEfficiency({ maximums: Object.fromEntries(Object.entries(ratchet.maximums).filter(([k]) => k.startsWith('verify.efficiency.'))) }, keptFolder(dir), counts);
    assert.deepEqual(r.problems.filter(p => /no such efficiency line/.test(p)), []);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('every test group\'s dotnet test gets its name and the work folder, and the stage starts the folder empty', () => {
  const groups = readFileSync(join(build, 'test-groups.sh'), 'utf8');
  assert.match(groups, /ERP_VERIFY_GROUP="\$name" ERP_VERIFY_WORK_DIR="\$out\/verify-work" \\\n\s+dotnet test "\$@"/);
  assert.match(groups, /rm -rf "\$ERP_GATE_SHARD_DIR" "\$out\/verify-work"\n\s+mkdir -p "\$ERP_GATE_SHARD_DIR" "\$out\/verify-work"/);
  // The names the .NET side reads are the ones the script sets.
  const work = readFileSync(join(root, 'tests', 'Erp.Testing', 'VerifyWork.cs'), 'utf8');
  assert.match(work, /DirectoryVariable = "ERP_VERIFY_WORK_DIR"/);
  assert.match(work, /GroupVariable = "ERP_VERIFY_GROUP"/);
  // Every test host counts its requests: the counter sits in the startup filter every host installs.
  const recorder = readFileSync(join(root, 'tests', 'Erp.Testing', 'RequestInputRecorder.cs'), 'utf8');
  assert.match(recorder, /VerifyWork\.RequestServed\(\);\s+recorder\.Watch\(context\);/);
});

test('own_containers_summary gives each group\'s test PostgreSQL servers their processor time', () => {
  const dir = mkdtempSync(join(tmpdir(), 'erp-own-'));
  try {
    const file = join(dir, 'samples');
    writeFileSync(file, [
      '100 probe 40', '100 c s1 stage 10000000 1', '100 c d1 test-db 2000000 1', '100 g d1 http-0', '100 c d2 test-db 1000000 1', '100 g d2 gates-rest',
      '105 probe 40', '105 c s1 stage 20000000 1', '105 c d1 test-db 5000000 1', '105 g d1 http-0', '105 c d2 test-db 3000000 1', '105 g d2 gates-rest',
      '105 c d3 test-db 4000000 1', '105 g d3 gates-rest', '105 c d4 test-db 500000 1',
    ].join('\n') + '\n');
    const r = spawnSync('bash', ['-c', 'source "$1"; own_containers_summary "$2"', 'bash', join(build, 'verify-processes.sh'), file], { encoding: 'utf8' });
    assert.equal(r.status, 0, r.stderr);
    const lines = r.stdout.trim().split('\n');
    assert.ok(lines.includes('group-db http-0 5.0 1'), r.stdout);
    assert.ok(lines.includes('group-db gates-rest 7.0 2'), r.stdout);
    // The kinds are summed as before (d4 has no group and still counts as a test server).
    assert.ok(lines.includes('containers test-db 12.5 4'), r.stdout);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});
