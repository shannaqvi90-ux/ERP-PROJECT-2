// Checks gauntlet/ratchet.json after a verify run:
//  - against the committed version (base): minimums may only rise, maximums only fall, no key may
//    disappear (CLAUDE.md rule 9);
//  - the suite counts of this run (.NET tests from TRX, web unit tests, end-to-end tests) reach the
//    suite minimums, and nothing failed or was skipped;
//  - on a quiet machine, the wall time of ./erp verify stays under the maximum verify.quietSeconds
//    (./erp writes verify-seconds, the machine's load when the run started and when its stages were
//    over, and a sample of the load every 15 s in between; a run is judged when every reading was
//    quiet, and a run that was busy at any reading is reported but not judged, since other work
//    decides its time);
//  - on every run, the processor time of the verify stages stays under the maximum verify.cpuSeconds,
//    unless "reportOnly" names it with the owner decision that made it report only;
//  - the efficiency lines (build/efficiency.mjs, round 29, owner decision #86): processor time per unit
//    of work, each judged when the file has a maximum "verify.efficiency.<line>", else report only.
// Usage: node ratchet-check.mjs <ratchet.json> <out-dir> [base-ratchet.json]
import { existsSync, readdirSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { judgeEfficiency } from "./efficiency.mjs";

const [ratchetPath, outDir, basePath] = process.argv.slice(2);
// A machine counts as quiet when its one-minute load average is at most this much per CPU at every
// reading of the run (other agents' builds and tests push it far above).
const QUIET_LOAD_PER_CPU = 0.5;
const ratchet = JSON.parse(readFileSync(ratchetPath, "utf8"));
const problems = [];
// Maximums the owner made report only ("reportOnly": { key: reason }): printed every run, judged never.
// A reason must name the owner decision (for example "owner decision #86"), and the key must still be a
// maximum (it is kept, and may still only fall).
const reportOnly = ratchet.reportOnly ?? {};
for (const [key, reason] of Object.entries(reportOnly)) {
  if (ratchet.maximums?.[key] === undefined) problems.push(`reportOnly names ${key}, which is no maximum`);
  if (typeof reason !== "string" || !/#\d+/.test(reason)) problems.push(`reportOnly ${key}: the reason must name the owner decision that made it report only (for example "owner decision #86"), got ${JSON.stringify(reason)}`);
}
const judgedMaximum = (key) => !(key in reportOnly);

if (basePath && existsSync(basePath)) {
  const base = JSON.parse(readFileSync(basePath, "utf8"));
  for (const [key, value] of Object.entries(base.minimums ?? {})) {
    const now = ratchet.minimums?.[key];
    if (now === undefined) problems.push(`minimum ${key} was removed (was ${value})`);
    else if (now < value) problems.push(`minimum ${key} went down: ${value} -> ${now}`);
  }
  for (const [key, value] of Object.entries(base.maximums ?? {})) {
    const now = ratchet.maximums?.[key];
    if (now === undefined) problems.push(`maximum ${key} was removed (was ${value})`);
    else if (now > value) problems.push(`maximum ${key} went up: ${value} -> ${now}`);
  }
} else {
  console.log("ratchet: no committed base to compare with (first version)");
}

const counts = { dotnet: { passed: 0, failed: 0, skipped: 0 }, web: { passed: 0, failed: 0, skipped: 0 }, e2e: { passed: 0, failed: 0, skipped: 0 }, compare: { passed: 0, failed: 0, skipped: 0 }, build: { passed: 0, failed: 0, skipped: 0 } };
const trxDir = join(outDir, "trx");
if (existsSync(trxDir)) {
  for (const file of readdirSync(trxDir).filter((f) => f.endsWith(".trx"))) {
    const xml = readFileSync(join(trxDir, file), "utf8");
    const m = /<Counters\s[^>]*total="(\d+)"[^>]*passed="(\d+)"[^>]*failed="(\d+)"/.exec(xml);
    if (m) {
      counts.dotnet.passed += Number(m[2]);
      counts.dotnet.failed += Number(m[3]);
      counts.dotnet.skipped += Number(m[1]) - Number(m[2]) - Number(m[3]);
    }
  }
}
const vitest = join(outDir, "vitest.json");
if (existsSync(vitest)) {
  const v = JSON.parse(readFileSync(vitest, "utf8"));
  counts.web = { passed: v.numPassedTests, failed: v.numFailedTests, skipped: v.numPendingTests + (v.numTodoTests ?? 0) };
}
const e2e = join(outDir, "e2e.json");
if (existsSync(e2e)) {
  const r = JSON.parse(readFileSync(e2e, "utf8"));
  counts.e2e = { passed: r.stats.expected, failed: r.stats.unexpected + r.stats.flaky, skipped: r.stats.skipped };
}

// Comparison harness (gauntlet/compare) and the verify machinery's own tests (build/): node:test
// JUnit reports.
for (const [file, into] of [["compare-junit.xml", counts.compare], ["build-junit.xml", counts.build]]) {
  const path = join(outDir, file);
  if (!existsSync(path)) continue;
  const xml = readFileSync(path, "utf8");
  const cases = xml.match(/<testcase\b[\s\S]*?(?:\/>|<\/testcase>)/g) ?? [];
  for (const c of cases) {
    if (/<failure\b/.test(c) || /<error\b/.test(c)) into.failed++;
    else if (/<skipped\b/.test(c)) into.skipped++;
    else into.passed++;
  }
}

const suite = [
  ["suite.dotnetTests", counts.dotnet],
  ["suite.webUnitTests", counts.web],
  ["suite.e2eTests", counts.e2e],
  ["suite.compareTests", counts.compare],
  ["suite.buildTests", counts.build],
];
for (const [key, c] of suite) {
  const min = ratchet.minimums?.[key];
  if (min === undefined) problems.push(`ratchet has no minimum ${key}`);
  else if (c.passed < min) problems.push(`${key}: ${c.passed} passed, ratchet minimum ${min}`);
  if (c.failed > 0) problems.push(`${key}: ${c.failed} failed`);
  if (c.skipped > 0) problems.push(`${key}: ${c.skipped} skipped (skipping is weakening)`);
}

// Wall time on a quiet machine (the suite must not creep back to the 75-100 minutes of wave 1).
const secondsFile = join(outDir, "verify-seconds");
const loadFile = join(outDir, "verify-start-load");
const endLoadFile = join(outDir, "verify-end-load");
const maxSeconds = ratchet.maximums?.["verify.quietSeconds"];
if (maxSeconds === undefined) problems.push("ratchet has no maximum verify.quietSeconds");
if (existsSync(secondsFile)) {
  const seconds = Number(readFileSync(secondsFile, "utf8").trim());
  const loadOf = (file) => (existsSync(file) ? readFileSync(file, "utf8").trim().split(/\s+/).map(Number) : [NaN, NaN]);
  const isQuiet = ([l, n]) => Number.isFinite(l) && Number.isFinite(n) && n > 0 && l / n <= QUIET_LOAD_PER_CPU;
  // Quiet at the start, at every sample taken while the stages ran (round 9: two readings, at the
  // start and the end, judged quiet a run that was busy only in the middle, load 0.28 at the start,
  // 68-74 mid-run, 4.76 at the end, which then failed with every test green), and again once every
  // stage is over (other work that started during the run and is still going shows there).
  const [load, cpus] = loadOf(loadFile);
  const [endLoad] = loadOf(endLoadFile);
  const samplesFile = join(outDir, "verify-load-samples");
  const samples = existsSync(samplesFile)
    ? readFileSync(samplesFile, "utf8").split("\n").map((line) => line.trim().split(/\s+/).map(Number)).filter((v) => v.length === 3 && v.every(Number.isFinite)).map(([, l, n]) => [l, n])
    : [];
  const readings = [[load, cpus], loadOf(endLoadFile), ...samples];
  const quiet = readings.every(isQuiet);
  const highest = Math.max(...readings.map(([l]) => (Number.isFinite(l) ? l : -Infinity)));
  const during = `load ${load} at the start, ${endLoad} at the end, highest ${highest} over ${readings.length} readings (${samples.length} samples while the stages ran) on ${cpus} CPUs`;
  const judged = quiet ? `judged: ${during}` : `not judged: the machine was busy (${during}; quiet is at most ${QUIET_LOAD_PER_CPU} per CPU at every reading)`;
  console.log(`\nverify wall time before the ratchet: ${seconds} s (maximum on a quiet machine ${maxSeconds} s; ${judged})`);
  if (quiet && maxSeconds !== undefined && seconds > maxSeconds) {
    problems.push(`verify.quietSeconds: ./erp verify took ${seconds} s on a quiet machine (${during}), maximum ${maxSeconds} s`);
  }
}

// Processor time of the verify stages (each stage's container writes cpu-<stage> when it ends):
// judged on every run, busy machine or not, since other agents' load changes it far less than the
// wall time. A stage that wrote nothing makes the check blind, which fails too.
const maxCpu = ratchet.maximums?.["verify.cpuSeconds"];
if (maxCpu === undefined) problems.push("ratchet has no maximum verify.cpuSeconds");
if (existsSync(secondsFile)) {
  const stages = ["dotnet", "web", "e2e", "timing"];
  const missing = stages.filter((s) => !existsSync(join(outDir, `cpu-${s}`)));
  const perStage = stages.filter((s) => !missing.includes(s)).map((s) => [s, Number(readFileSync(join(outDir, `cpu-${s}`), "utf8").trim())]);
  const unreadable = perStage.filter(([, v]) => !Number.isFinite(v) || v <= 0).map(([s]) => s);
  if (missing.length > 0 || unreadable.length > 0) {
    problems.push(`verify.cpuSeconds: no processor time from stage(s) ${[...missing, ...unreadable].join(", ")} (the check would be blind)`);
  } else {
    const cpu = perStage.reduce((sum, [, v]) => sum + v, 0);
    const cpuJudged = judgedMaximum("verify.cpuSeconds");
    console.log(`verify processor time: ${cpu.toFixed(0)} s (${perStage.map(([s, v]) => `${s} ${v.toFixed(0)}`).join(", ")}; maximum ${maxCpu} s` +
      `${cpuJudged ? "" : `; report only: ${reportOnly["verify.cpuSeconds"]}`})`);
    if (cpuJudged && maxCpu !== undefined && cpu > maxCpu) {
      problems.push(`verify.cpuSeconds: the verify stages used ${cpu.toFixed(0)} processor seconds, maximum ${maxCpu}`);
    }
    // Report only (needs-human #35): the whole machine's busy processor time over the run, which
    // ./erp verify writes as cpu-machine, and what the verify's stages did not account for (other
    // work beside the verify, the Docker engine, the slot waiters). Nothing here passes or fails.
    const machineFile = join(outDir, "cpu-machine");
    const machine = existsSync(machineFile) ? Number(readFileSync(machineFile, "utf8").trim()) : NaN;
    if (Number.isFinite(machine) && machine > 0) {
      const other = machine - cpu;
      console.log(`machine processor time over the run: ${machine.toFixed(0)} s; verify stages ${cpu.toFixed(0)} s; other work beside the verify ${other.toFixed(0)} s (${((other / machine) * 100).toFixed(1)} % of the machine's)`);
    } else {
      console.log("machine processor time over the run: not recorded (no cpu-machine)");
    }
    // Report only (round 28): the run's own containers beside its stages (its test PostgreSQL servers
    // and its clean stack), so "other work" is other runs' and the machine's own, the contention the
    // run met, and memory. Written by ./erp verify (build/verify-processes.sh own_containers_summary).
    for (const line of ownContainersReport(join(outDir, "cpu-own-containers"), cpu, machine)) console.log(line);
  }
}

/** The lines the ratchet check prints from cpu-own-containers (none when the run did not write it). */
export function ownContainersReport(file, stagesCpu, machine) {
  if (!existsSync(file)) return ["the run's own containers: not recorded (no cpu-own-containers)"];
  const facts = readFileSync(file, "utf8").split("\n").map((l) => l.trim().split(/\s+/)).filter((f) => f.length > 1);
  const containers = Object.fromEntries(facts.filter((f) => f[0] === "containers").map((f) => [f[1], { seconds: Number(f[2]), count: Number(f[3]) }]));
  const lines = [];
  const besides = ["test-db", "stack"].filter((k) => containers[k]);
  const beside = besides.reduce((sum, k) => sum + containers[k].seconds, 0);
  const named = { "test-db": "test PostgreSQL servers", stack: "clean stack" };
  const parts = besides.map((k) => `${named[k]} ${containers[k].seconds.toFixed(0)} s (${containers[k].count} containers)`);
  lines.push(`the run's own containers beside its stages: ${parts.length ? parts.join(", ") : "none found"}; the run's own processor time in all ${(stagesCpu + beside).toFixed(0)} s`);
  if (Number.isFinite(machine) && machine > 0) {
    const other = machine - stagesCpu - beside;
    lines.push(`other runs' and the machine's own work beside the verify: ${other.toFixed(0)} s (${((other / machine) * 100).toFixed(1)} % of the machine's)`);
  }
  const memory = facts.find((f) => f[0] === "memory");
  if (memory) lines.push(`memory: the run's own containers together at most ${Number(memory[1]).toFixed(1)} GB; the machine's available memory at its lowest ${Number(memory[2]) < 0 ? "not recorded" : `${Number(memory[2]).toFixed(1)} GB`}`);
  const probe = facts.find((f) => f[0] === "probe");
  const quietest = facts.find((f) => f[0] === "quietest");
  if (probe && quietest) {
    const [fastest, mean, slowest, readings] = probe.slice(1).map(Number);
    lines.push(`contention probe (fixed arithmetic, ${readings} readings): fastest ${fastest} ms, mean ${mean} ms, slowest ${slowest} ms; ` +
      `the stage containers' sampled ${Number(quietest[2]).toFixed(0)} processor seconds would be about ${Number(quietest[1]).toFixed(0)} s at the run's quietest contention (report only)`);
  }
  return lines;
}

// Efficiency (round 29, owner decision #86): judged per line once its maximum is set; printed always.
if (existsSync(secondsFile)) {
  const efficiency = judgeEfficiency(ratchet, outDir, counts);
  for (const line of efficiency.printed) console.log(line);
  problems.push(...efficiency.problems);
}

console.log("\nTest counts this run:");
for (const [key, c] of suite) console.log(`  ${key.padEnd(22)} passed ${String(c.passed).padStart(5)}  failed ${c.failed}  skipped ${c.skipped}  (minimum ${ratchet.minimums?.[key]})`);

if (problems.length > 0) {
  console.error("\nRatchet check FAILED:\n  " + problems.join("\n  "));
  process.exit(1);
}
console.log("Ratchet check passed.");
