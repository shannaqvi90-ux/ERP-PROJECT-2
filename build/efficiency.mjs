// The verify's efficiency lines (round 29, owner decision #86 of 2026-12-11): processor time judged per
// unit of work, not by the size of the suite. Every new endpoint makes the shared gates attack more (p13:
// endpoints 307 -> 395, tenant A's requests 2.40 M -> 3.89 M, processor time per request unchanged), so
// verify.cpuSeconds grows with every piece even when nothing got slower; these lines do not.
//
// Each line divides a part's own processor time (the test processes of its groups, `cpu-group-<name>`, or
// a stage container's own cgroup, `cpu-<stage>`: no other run's process is counted in either) by the work
// that part did:
//
//   g1HttpMsPerRequest          the four G1 HTTP attack shares and their judge, per request the shares
//                               sent (tenant A's attack requests + tenant B's victim requests, from the
//                               shares' own result files)
//   g1NonInterferenceMsPerRequest
//                               the three G1 non-interference shares and their judge, per request sent
//   gatesRestMsPerRequest       the gate group with the G2 matrices, the rule gates and the other G1
//                               classes, per request its test hosts served (Erp.Testing.VerifyWork)
//   selfHttpMsPerRequest        the HTTP attack's self-tests, per request their test hosts served
//   gateOtherGroupsSeconds      every other gate group (listvolume, self-company, self-noninterference and
//                               any group added later), absolute
//   dotnetBuildAndModuleTestsSecondsPerTest
//                               the rest of the .NET stage (build, listing and partition check, every
//                               module test project), per module test listed
//   webSecondsPerTest           the web stage, per web unit, harness and build test passed
//   e2eSecondsPerTest           the end-to-end stage, per end-to-end test passed
//   timingSeconds               the timing budgets' stage, absolute
//
// A line is judged when gauntlet/ratchet.json has a maximum "verify.efficiency.<line>"; without one it is
// printed as report only. A judged line whose numbers are missing fails (the check would be blind).
// Beside the lines, report only: each share's figure, each group's test PostgreSQL time (the run's own
// container report, round 28), the G2 matrices' cells, and figures per attacked endpoint.
import { existsSync, readdirSync, readFileSync } from "node:fs";
import { join } from "node:path";

export const PREFIX = "verify.efficiency.";

const readNumber = (file) => {
  if (!existsSync(file)) return undefined;
  const n = Number(readFileSync(file, "utf8").trim());
  return Number.isFinite(n) ? n : undefined;
};

const readJson = (file) => {
  try {
    return JSON.parse(readFileSync(file, "utf8"));
  } catch {
    return undefined;
  }
};

/** Each group's own processor seconds: { name: seconds }. */
export function groupSeconds(outDir) {
  const groups = {};
  if (!existsSync(outDir)) return groups;
  for (const f of readdirSync(outDir)) {
    const m = /^cpu-group-(.+)$/.exec(f);
    if (!m) continue;
    const v = readNumber(join(outDir, f));
    if (v !== undefined) groups[m[1]] = v;
  }
  return groups;
}

/** The work files of each group: { group: { requests, units: { name: n }, processes } }. */
export function groupWork(outDir) {
  const dir = join(outDir, "verify-work");
  const work = {};
  if (!existsSync(dir)) return work;
  for (const f of readdirSync(dir).filter((x) => /^work-.+-\d+\.json$/.test(x))) {
    const j = readJson(join(dir, f));
    if (!j || typeof j.group !== "string" || !Number.isFinite(j.requests)) continue;
    const w = (work[j.group] ??= { requests: 0, units: {}, processes: 0 });
    w.requests += j.requests;
    w.processes++;
    for (const [k, v] of Object.entries(j.units ?? {})) if (Number.isFinite(v)) w.units[k] = (w.units[k] ?? 0) + v;
  }
  return work;
}

/** Each group's test PostgreSQL seconds from cpu-own-containers ("group-db <group> <s> <n>"). */
export function groupDatabaseSeconds(outDir) {
  const file = join(outDir, "cpu-own-containers");
  const db = {};
  if (!existsSync(file)) return db;
  for (const line of readFileSync(file, "utf8").split("\n")) {
    const f = line.trim().split(/\s+/);
    if (f[0] === "group-db" && f.length >= 4 && Number.isFinite(Number(f[2]))) db[f[1]] = { seconds: Number(f[2]), count: Number(f[3]) };
  }
  return db;
}

function shards(outDir, pattern) {
  const dir = join(outDir, "g1-http-shards");
  if (!existsSync(dir)) return [];
  return readdirSync(dir).filter((f) => pattern.test(f)).sort().map((f) => ({ file: f, json: readJson(join(dir, f)) }));
}

const HTTP_SHARE = /^http-(\d+)$/;
const NI_SHARE = /^ni-(\d+)$/;
const NAMED = new Set(["gates-rest", "self-http", "projects", "http-judge", "ni-judge"]);

/** The groups whose time no request-based line takes: every gate group but the shares, judges, gates-rest
 *  and self-http, and not the module tests (projects). */
export function otherGateGroups(groups) {
  return Object.keys(groups).filter((g) => !NAMED.has(g) && !HTTP_SHARE.test(g) && !NI_SHARE.test(g)).sort();
}

/**
 * The efficiency lines of one run. `counts` are the ratchet check's test counts ({ web, compare, build,
 * e2e }: { passed }). Each line: { key, unit, value (undefined when not measurable), seconds, work,
 * workName, why (when not measurable) }. Report lines: strings.
 */
export function efficiencyLines(outDir, counts) {
  const groups = groupSeconds(outDir);
  const work = groupWork(outDir);
  const db = groupDatabaseSeconds(outDir);
  const lines = [];
  const report = [];
  const line = (key, unit, seconds, work, workName, why) => {
    const ok = Number.isFinite(seconds) && seconds > 0 && Number.isFinite(work) && work > 0 && !why;
    const scale = unit === "ms" ? 1000 : 1; // "ms" per unit, or "s/unit" (seconds per unit)
    lines.push({ key, unit, seconds, work, workName, value: ok ? (seconds * scale) / work : undefined, why: ok ? undefined : why ?? "no processor time or no work recorded" });
  };
  const absolute = (key, seconds, why) => {
    const ok = Number.isFinite(seconds) && seconds > 0 && !why;
    lines.push({ key, unit: "s", seconds, work: undefined, workName: undefined, value: ok ? seconds : undefined, why: ok ? undefined : why ?? "no processor time recorded" });
  };

  // G1 HTTP attack: the shares' own result files count what each share sent.
  const httpGroups = Object.keys(groups).filter((g) => HTTP_SHARE.test(g)).sort();
  const httpFiles = shards(outDir, /^g1-http-attack-shard-\d+-of-\d+\.json$/);
  {
    let seconds = 0, requests = 0, why;
    const per = [];
    if (httpGroups.length === 0) why = "no HTTP share ran";
    else if (httpFiles.length !== httpGroups.length) why = `${httpGroups.length} HTTP share groups but ${httpFiles.length} share result files`;
    for (const g of httpGroups) {
      const k = Number(HTTP_SHARE.exec(g)[1]);
      const file = httpFiles.find((s) => s.json?.Index === k);
      const c = file?.json?.Counters;
      const sent = c ? (c.Requests ?? NaN) + (c.VictimRequests ?? NaN) : NaN;
      if (!Number.isFinite(sent) || sent <= 0) why ??= `share ${k} has no request counts`;
      seconds += groups[g];
      requests += Number.isFinite(sent) ? sent : 0;
      per.push(`${g} ${Number.isFinite(sent) && sent > 0 ? ((groups[g] * 1000) / sent).toFixed(3) : "?"}`);
    }
    if (groups["http-judge"] !== undefined) seconds += groups["http-judge"];
    line("g1HttpMsPerRequest", "ms", seconds, requests, "requests sent by the shares (tenant A's attack + tenant B's)", why);
    if (per.length) report.push(`G1 HTTP shares, ms per request: ${per.join(", ")}`);
    const endpoints = httpFiles[0]?.json?.Lists?.AllEndpointKeys?.length;
    if (endpoints && seconds > 0) report.push(`G1 HTTP attack: ${endpoints} endpoints attacked, ${(seconds / endpoints).toFixed(1)} processor seconds per endpoint (report only: it grows with each endpoint's requests)`);
  }

  // G1 non-interference.
  {
    const niGroups = Object.keys(groups).filter((g) => NI_SHARE.test(g)).sort();
    const niFiles = shards(outDir, /^g1-noninterference-shard-\d+-of-\d+\.json$/);
    let why;
    if (niGroups.length === 0) why = "no non-interference share ran";
    else if (niFiles.length !== niGroups.length) why = `${niGroups.length} non-interference share groups but ${niFiles.length} share result files`;
    const requests = niFiles.reduce((s, f) => s + (Number.isFinite(f.json?.Requests) ? f.json.Requests : NaN), 0);
    const seconds = niGroups.reduce((s, g) => s + groups[g], 0) + (groups["ni-judge"] ?? 0);
    line("g1NonInterferenceMsPerRequest", "ms", seconds, requests, "requests sent by the shares", why);
  }

  // Groups judged by the requests their test hosts served.
  for (const [key, group] of [["gatesRestMsPerRequest", "gates-rest"], ["selfHttpMsPerRequest", "self-http"]]) {
    const w = work[group];
    line(key, "ms", groups[group], w?.requests, `requests served by ${group}'s test hosts`, groups[group] === undefined ? `group ${group} did not run` : w ? undefined : `no work file from ${group} (verify-work/work-${group}-<pid>.json)`);
  }
  const cells = work["gates-rest"]?.units ?? {};
  for (const name of ["g2.grantMatrixCells", "g2.denyMatrixCells"]) {
    if (cells[name] > 0 && groups["gates-rest"] > 0) report.push(`${name}: ${cells[name]}; gates-rest ${((groups["gates-rest"] * 1000) / cells[name]).toFixed(1)} ms per cell (report only: the group's time is not the matrices' alone)`);
  }

  // Every other gate group, absolute.
  {
    const others = otherGateGroups(groups);
    const seconds = others.reduce((s, g) => s + groups[g], 0);
    absolute("gateOtherGroupsSeconds", seconds, others.length ? undefined : "no other gate group ran");
    if (others.length) report.push(`other gate groups: ${others.map((g) => `${g} ${groups[g].toFixed(0)} s`).join(", ")}`);
  }

  // The rest of the .NET stage (build, listing, module tests), per module test listed.
  {
    const dotnet = readNumber(join(outDir, "cpu-dotnet"));
    const gateGroups = Object.keys(groups).filter((g) => g !== "projects");
    const rest = dotnet === undefined ? undefined : dotnet - gateGroups.reduce((s, g) => s + groups[g], 0);
    const listing = join(outDir, "groups", "projects.txt");
    const listed = existsSync(listing) ? readFileSync(listing, "utf8").split("\n").filter((l) => l.trim()).length : undefined;
    line("dotnetBuildAndModuleTestsSecondsPerTest", "s/unit", rest, listed, "module tests listed (groups/projects.txt)",
      dotnet === undefined ? "no cpu-dotnet" : listed ? undefined : "no listing of the module tests (groups/projects.txt)");
  }

  // The other stages.
  const tests = (...kinds) => kinds.reduce((s, k) => s + (counts?.[k]?.passed ?? 0), 0);
  line("webSecondsPerTest", "s/unit", readNumber(join(outDir, "cpu-web")), tests("web", "compare", "build"), "web unit, harness and build tests passed");
  line("e2eSecondsPerTest", "s/unit", readNumber(join(outDir, "cpu-e2e")), tests("e2e"), "end-to-end tests passed");
  absolute("timingSeconds", readNumber(join(outDir, "cpu-timing")));

  // The run's own databases, per group (report only).
  const dbGroups = Object.keys(db).sort();
  if (dbGroups.length) report.push(`test PostgreSQL processor time by group (report only): ${dbGroups.map((g) => `${g} ${db[g].seconds.toFixed(0)} s`).join(", ")}`);
  for (const [group, w] of Object.entries(work).sort()) {
    if (groups[group] > 0 && w.requests > 0 && !["gates-rest", "self-http"].includes(group)) {
      report.push(`${group}: ${w.requests} requests served, ${((groups[group] * 1000) / w.requests).toFixed(3)} ms per request (report only)`);
    }
  }
  return { lines, report };
}

const format = (l) => {
  if (l.value === undefined) return "not measured";
  if (l.unit === "s") return `${l.value.toFixed(0)} s`;
  return l.unit === "ms" ? `${l.value.toFixed(3)} ms` : `${l.value.toFixed(3)} s`;
};

/**
 * Judges the lines against `ratchet.maximums["verify.efficiency.<key>"]`: returns { printed, problems }.
 * A line with a maximum is judged; one without is report only. A judged line that could not be measured
 * is a problem.
 */
export function judgeEfficiency(ratchet, outDir, counts) {
  const { lines, report } = efficiencyLines(outDir, counts);
  const printed = ["", "Efficiency (owner decision #86: processor time per unit of work; each part's own processes only):"];
  const problems = [];
  for (const l of lines) {
    const max = ratchet.maximums?.[PREFIX + l.key];
    const judged = max !== undefined;
    const per = l.work !== undefined && l.value !== undefined ? ` (${l.seconds.toFixed(0)} s / ${l.work} ${l.workName})` : "";
    const verdict = judged ? `judged, maximum ${max}` : "report only, no maximum set";
    printed.push(`  ${l.key.padEnd(40)} ${format(l)}${per}; ${verdict}${l.why ? `; ${l.why}` : ""}`);
    if (!judged) continue;
    if (l.value === undefined) problems.push(`${PREFIX}${l.key}: not measured (${l.why}); the check would be blind`);
    else if (l.value > max) problems.push(`${PREFIX}${l.key}: ${format(l)}, maximum ${max}${per}`);
  }
  for (const r of report) printed.push(`  ${r}`);
  // A maximum for a line this check does not know judges nothing: name it.
  const known = new Set(lines.map((l) => PREFIX + l.key));
  for (const key of Object.keys(ratchet.maximums ?? {}).filter((k) => k.startsWith(PREFIX) && !known.has(k))) {
    problems.push(`${key}: no such efficiency line (known: ${[...known].join(", ")})`);
  }
  return { printed, problems };
}
