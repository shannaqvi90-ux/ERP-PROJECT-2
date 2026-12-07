// Tests of ./erp verify's .NET test groups (build/test-groups.sh), run with a stand-in `dotnet` that lists
// and "runs" a small solution by the same filter rules as `dotnet test`: the groups, the partition check,
// the schedule and the check that each group ran what it listed. Round 26 (critic p00 r25, plant V25): a
// one-letter typo in a group's filter matched no test, `dotnet test` exited 0, the group was written
// 'passed' and G1ListVolumeTests never ran with the verify green. Each planted fault below must fail the
// stage; the unplanted control must pass it.
import { spawnSync } from 'node:child_process';
import { chmodSync, mkdtempSync, mkdirSync, readFileSync, writeFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import test from 'node:test';
import assert from 'node:assert/strict';

const build = dirname(fileURLToPath(import.meta.url));
const GATES = 'tests/Erp.Gates.Tests/Erp.Gates.Tests.csproj';
const KERNEL = 'tests/Erp.Kernel.Tests/Erp.Kernel.Tests.csproj';

// The stand-in solution: every kind of gate test the groups are cut by, a theory, timing budgets.
const T = (name, traits = {}) => ({ name, traits });
const FIXTURE = {
  [KERNEL]: [
    T('Erp.Kernel.Tests.MoneyTests.Adds_in_one_currency'),
    T('Erp.Kernel.Tests.MoneyTests.Rounds(places: 2)'),
    T('Erp.Kernel.Tests.MoneyTests.Rounds(places: 4)'),
    T('Erp.Kernel.Tests.Budgets.Sign_in_is_fast', { Load: 'Timing' }),
  ],
  [GATES]: [
    T('Erp.Gates.Tests.G1.G1ListVolumeTests.Every_list_answers_each_tenant_from_its_own_rows_at_demo_volume'),
    T('Erp.Gates.Tests.G1.G1ListVolumeTests.The_volume_check_catches_totals_taken_from_whole_table_figures'),
    ...[0, 1, 2, 3].map((k) => T(`Erp.Gates.Tests.G1.G1HttpIsolationTests.Share_${k}`, { Shard: String(k) })),
    T('Erp.Gates.Tests.G1.G1HttpIsolationTests.Tenant_A_cannot_reach_tenant_B', { Judge: 'http-attack' }),
    ...[0, 1, 2].map((k) => T(`Erp.Gates.Tests.G1.G1NonInterferenceTests.Share_${k}`, { NiShard: String(k) })),
    T('Erp.Gates.Tests.G1.G1NonInterferenceTests.What_A_is_answered_never_depends_on_B', { Judge: 'noninterference' }),
    T('Erp.Gates.Tests.SelfTests.GateSelfTests.The_HTTP_attack_catches_planted_leaks', { Process: 'self-http' }),
    T('Erp.Gates.Tests.SelfTests.GateSelfTests.The_company_attack_catches_planted_leaks', { Process: 'self-company' }),
    T('Erp.Gates.Tests.SelfTests.GateSelfTests.The_company_policy_check_catches_a_table', { Process: 'self-company' }),
    T('Erp.Gates.Tests.SelfTests.GateSelfTests.A_quick_self_test'),
    T('Erp.Gates.Tests.SelfTests.NonInterferenceSelfTests.The_differential_catches_a_shared_cache', { Process: 'self-noninterference' }),
    T('Erp.Gates.Tests.G2.G2PermissionTests.No_roles_no_access'),
    T('Erp.Gates.Tests.G2.WriteSetTests.Writes_only_its_rows(kind: "identity.users")'),
    T('Erp.Gates.Tests.G2.WriteSetTests.Writes_only_its_rows(kind: "contacts.contacts")'),
    T('Erp.Gates.Tests.Rules.Budgets.The_list_is_fast', { Load: 'Timing' }),
  ],
};

// The stand-in `dotnet test`: --list-tests prints the matches the way dotnet does; a run writes one trx per
// project with a match (prefix from the trx logger) and exits 0 when nothing matches, like dotnet.
// FAKE_EXTRA_TRAIT=<test>|<trait>|<value> gives a test one more trait; FAKE_RUN_NOTHING=<group> makes that group's run match nothing; FAKE_RUN_LESS=<group> leaves out its last
// test; FAKE_RUN_FAIL=<group> fails it.
const FAKE = String.raw`#!/usr/bin/env node
const fs = require('node:fs');
const path = require('node:path');
const fixture = JSON.parse(fs.readFileSync(process.env.FAKE_TESTS, 'utf8'));
if (process.env.FAKE_EXTRA_TRAIT) {
  const [name, trait, value] = process.env.FAKE_EXTRA_TRAIT.split('|');
  for (const tests of Object.values(fixture)) for (const t of tests) if (t.name === name) t.traits[trait] = value;
}
const args = process.argv.slice(2);
fs.appendFileSync(process.env.FAKE_LOG, args.join(' ') + '\n');
const at = (flag) => { const i = args.indexOf(flag); return i >= 0 ? args[i + 1] : undefined; };
const target = args[1];
const filter = at('--filter') ?? '';
const trx = args.map((a, i) => (args[i - 1] === '--logger' && a.startsWith('trx') ? a : null)).find(Boolean);
const prefix = trx ? /LogFilePrefix=([^;]+)/.exec(trx)[1] : null;
const dir = at('--results-directory');
const fqn = (name) => name.replace(/\(.*$/, '');
function holds(t, cond) {
  const m = /^(\w+)(!=|!~|=|~)(.*)$/.exec(cond);
  if (!m) { console.error('bad filter ' + cond); process.exit(9); }
  const [, prop, op, value] = m;
  const v = prop === 'FullyQualifiedName' ? fqn(t.name) : t.traits[prop];
  if (op === '=') return v === value;
  if (op === '!=') return v !== value;
  if (op === '~') return v !== undefined && v.includes(value);
  return v === undefined || !v.includes(value);
}
const matches = (t) => !filter || filter.split('|').some((alt) => alt.split('&').every((c) => holds(t, c)));
const projects = target.endsWith('.slnx') ? [...fs.readFileSync(target, 'utf8').matchAll(/tests\/[^"]*\.csproj/g)].map((m) => m[0]) : [target];
const esc = (s) => s.replace(/&/g, '&amp;').replace(/"/g, '&quot;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/'/g, '&apos;');
let n = 0;
for (const p of projects) {
  let tests = (fixture[p] ?? []).filter(matches);
  if (args.includes('--list-tests')) {
    console.log('Test run for /x/' + path.basename(p) + '.dll (.NETCoreApp,Version=v10.0)\nVSTest version 18.0.2 (x64)\n');
    if (tests.length === 0) { console.log('No test matches the given testcase filter ' + filter + ' in /x/A.dll'); process.exit(1); }
    console.log('The following Tests are available:');
    for (const t of tests) console.log('    ' + t.name);
    continue;
  }
  if (prefix === process.env.FAKE_RUN_NOTHING) tests = [];
  if (prefix === process.env.FAKE_RUN_LESS) tests = tests.slice(0, -1);
  if (tests.length === 0) { console.log('No test matches the given testcase filter ' + filter + ' in /x/A.dll'); continue; }
  fs.mkdirSync(dir, { recursive: true });
  const results = tests.map((t) => '<UnitTestResult executionId="x" testName="' + esc(t.name) + '" outcome="Passed" />').join('\n');
  fs.writeFileSync(path.join(dir, prefix + '_net10.0_' + process.pid + '-' + n++ + '.trx'), '<TestRun><Results>\n' + results + '\n</Results></TestRun>\n');
  console.log('Passed! - Failed: 0, Passed: ' + tests.length);
}
if (!args.includes('--list-tests') && prefix === process.env.FAKE_RUN_FAIL) process.exit(1);
`;

function stage({ plant = (s) => s, env = {} } = {}) {
  const dir = mkdtempSync(join(tmpdir(), 'test-groups-'));
  try {
    mkdirSync(join(dir, 'bin'));
    mkdirSync(join(dir, 'out'));
    writeFileSync(join(dir, 'Erp.slnx'), `<Solution><Project Path="${KERNEL}" /><Project Path="${GATES}" /></Solution>`);
    writeFileSync(join(dir, 'tests.json'), JSON.stringify(FIXTURE));
    writeFileSync(join(dir, 'bin', 'dotnet'), FAKE);
    chmodSync(join(dir, 'bin', 'dotnet'), 0o755);
    const groups = plant(readFileSync(join(build, 'test-groups.sh'), 'utf8'));
    writeFileSync(join(dir, 'test-groups.sh'), groups);
    const r = spawnSync('bash', ['-c', `set -euo pipefail; source ${join(build, 'list-tests.sh')}; source test-groups.sh; run_test_groups "$PWD/out" Erp.slnx ${GATES}`], {
      cwd: dir,
      encoding: 'utf8',
      env: { ...process.env, PATH: `${join(dir, 'bin')}:${process.env.PATH}`, FAKE_TESTS: join(dir, 'tests.json'), FAKE_LOG: join(dir, 'dotnet.log'), ...env },
    });
    const runs = readFileSync(join(dir, 'dotnet.log'), 'utf8').split('\n').filter((l) => l.startsWith('test ') && !l.includes('--list-tests'));
    return { code: r.status, out: r.stdout + r.stderr, runs };
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}

const GROUPS = ['listvolume', 'ni-0', 'ni-1', 'ni-2', 'http-0', 'http-1', 'http-2', 'http-3', 'gates-rest', 'self-http', 'self-company', 'self-noninterference', 'projects', 'http-judge', 'ni-judge'];

test('control: every group lists, runs and passes; every test runs exactly once', () => {
  const r = stage();
  assert.equal(r.code, 0, r.out);
  for (const g of GROUPS) assert.match(r.out, new RegExp(`== ${g}: passed`), g);
  assert.match(r.out, /22 tests in 15 groups: each test in exactly one group, the group meant for it, and no group empty/);
  assert.equal(r.runs.length, GROUPS.length);
});

test('control: with no light lanes (ERP_VERIFY_LIGHT_LANES=0) and one heavy group at a time, the same groups pass', () => {
  const r = stage({ env: { ERP_VERIFY_LIGHT_LANES: '0', ERP_VERIFY_TEST_GROUPS: '1' } });
  assert.equal(r.code, 0, r.out);
  for (const g of GROUPS) assert.match(r.out, new RegExp(`== ${g}: passed`), g);
  assert.equal(r.runs.length, GROUPS.length);
});

// The critic's V25, and its neighbours: a filter that selects nothing, a class name typed wrong where it
// is excluded or selected, a group dropped from the table, a run that runs nothing or less than it listed.
for (const [what, plant, env, expect] of [
  ['V25: one letter of the listvolume filter changed (the filter matches nothing)',
    (s) => s.replace('Load!=Timing&FullyQualifiedName~$TG_LISTVOLUME_CLASS"', 'Load!=Timing&FullyQualifiedName~G1ListVolumeTest5"'), {},
    /Test group listvolume \(light, filter 'Load!=Timing&FullyQualifiedName~G1ListVolumeTest5'\) selects no test/],
  ['the class name typed wrong once, where it is both excluded and selected (G1ListVolumeTests would run in gates-rest)',
    (s) => s.replace('TG_LISTVOLUME_CLASS=G1ListVolumeTests', 'TG_LISTVOLUME_CLASS=G1ListVolumeTest5'), {},
    /G1ListVolumeTests\.Every_list[^\n]* is in group gates-rest/],
  ['the HTTP share filter typed wrong (its shares run nothing; the shares fall into gates-rest)',
    (s) => s.replace('echo "http-$k|heavy|$gates|Shard=$k"', 'echo "http-$k|heavy|$gates|Shard=x$k"'), {},
    /Test group http-0 .* selects no test/],
  ['a self-test process left out of the exclusions (its tests in two groups)',
    (s) => s.replace('local selftests=(self-http self-company self-noninterference)', 'local selftests=(self-http self-company)'), {},
    /not every test exactly once/],
  ['a group dropped from the table (its tests in no group)',
    (s) => s.replace(/^ {2}echo "self-company\|.*$/m, ''), {},
    /not every test exactly once[\s\S]*< Erp\.Gates\.Tests\.SelfTests\.GateSelfTests\.The_company_attack/],
  ['the projects group taking the gate tests too',
    (s) => s.replace('Load!=Timing&FullyQualifiedName!~Erp.Gates.Tests"', 'Load!=Timing"'), {},
    /in a group not meant for them \(rule: groups projects/],
  ['a broken membership rule (awk cannot read it): it must fail, never hold',
    (s) => s.replace("'listvolume :: ^Erp", "'listvolume :: (^Erp"), {},
    /Membership rule 'listvolume :: \(\^Erp[^']*' could not be checked/],
  ['a self-test group taking a test that is no self-test (its Process trait added to a G2 test)',
    (s) => s, { FAKE_EXTRA_TRAIT: 'Erp.Gates.Tests.G2.G2PermissionTests.No_roles_no_access|Process|self-http' },
    /in a group not meant for them \(rule: groups self-\(http\|company\|noninterference\)/],
  ['the listvolume run matches nothing although its listing did (exit 0, no trx)', (s) => s, { FAKE_RUN_NOTHING: 'listvolume' },
    /== listvolume: FAILED/],
  ['the gates-rest run leaves out a test it listed', (s) => s, { FAKE_RUN_LESS: 'gates-rest' }, /== gates-rest: FAILED/],
  ['the judge runs nothing', (s) => s, { FAKE_RUN_NOTHING: 'http-judge' }, /== http-judge: FAILED/],
  ['a group whose dotnet test fails', (s) => s, { FAKE_RUN_FAIL: 'ni-1' }, /== ni-1: FAILED/],
]) {
  test(`planted: ${what} fails the stage`, () => {
    const r = stage({ plant, env });
    assert.notEqual(r.code, 0, r.out);
    assert.match(r.out, expect);
  });
}

test('planted listing faults stop the stage before any test runs', () => {
  const r = stage({ plant: (s) => s.replace('TG_LISTVOLUME_CLASS=G1ListVolumeTests', 'TG_LISTVOLUME_CLASS=G1ListVolumeTest5') });
  assert.notEqual(r.code, 0);
  assert.equal(r.runs.length, 0, r.runs.join('\n'));
});

test('no group run is judged passed without its own results: a planted plant script must change the stage file only', () => {
  // The schedule has no filter of its own any more: verify-inside.sh's dotnet stage names none, so the
  // table in test-groups.sh is the only copy (the timing stage's Load=Timing is not a group).
  const inside = readFileSync(join(build, 'verify-inside.sh'), 'utf8');
  const dotnetStage = inside.slice(inside.indexOf('  dotnet)'), inside.indexOf('  timing)'));
  assert.doesNotMatch(dotnetStage, /--filter|FullyQualifiedName|Shard=/);
  assert.match(dotnetStage, /source \/work\/build\/test-groups\.sh/);
  assert.match(dotnetStage, /run_test_groups /);
});
