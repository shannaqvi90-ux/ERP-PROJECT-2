/**
 * Document number patterns, exactly as the server makes and checks them (NumberPattern in
 * src/Modules/Numbering/Erp.Modules.Numbering.Contracts): a prefix, the counter with leading zeros
 * to a number of digits, a suffix; prefix and suffix hold letters A to Z, digits, - / . _ # and the
 * tokens {YYYY}, {YY}, {MM} and {BRANCH}. The screen previews numbers with it as they are typed; the
 * shared examples in tests/Erp.Modules.Numbering.Tests/pattern-examples.json hold both sides equal.
 */

export type Reset = "never" | "yearly" | "monthly";

/** When the numbers may start again, in the order the screen offers them. */
export function resets(): Reset[] {
  return ["yearly", "monthly", "never"];
}

/** The tokens a prefix or suffix may hold. */
export function tokens(): string[] {
  return ["{YYYY}", "{YY}", "{MM}", "{BRANCH}"];
}

export const maxAffixLength = 30;
export const minPadding = 1;
export const maxPadding = 12;

const tokenPattern = /\{(?:YYYY|YY|MM|BRANCH)\}/g;
const literalPattern = /^[A-Za-z0-9\-/._#]*$/;

/** A date as yyyy-mm-dd, read without time zones. */
function parts(date: string): { year: number; month: number } {
  const [year, month] = date.split("-").map((p) => Number.parseInt(p, 10));
  return { year: year!, month: month! };
}

function expand(text: string, date: string, branch: string | null): string {
  const { year, month } = parts(date);
  return text.replace(tokenPattern, (token) => {
    switch (token) {
      case "{YYYY}":
        return String(year).padStart(4, "0");
      case "{YY}":
        return String(year % 100).padStart(2, "0");
      case "{MM}":
        return String(month).padStart(2, "0");
      default:
        return branch ?? "";
    }
  });
}

/** The number as printed. */
export function formatNumber(prefix: string, suffix: string, padding: number, date: string, branch: string | null, value: number): string {
  const digits = Math.min(Math.max(Number.isFinite(padding) ? padding : minPadding, minPadding), maxPadding);
  return expand(prefix, date, branch) + String(value).padStart(digits, "0") + expand(suffix, date, branch);
}

/** The period a date is counted in: "" (never starts again), "yyyy" or "yyyy-mm". */
export function periodOf(reset: Reset | string, date: string): string {
  const { year, month } = parts(date);
  if (reset === "yearly") return String(year).padStart(4, "0");
  if (reset === "monthly") return `${String(year).padStart(4, "0")}-${String(month).padStart(2, "0")}`;
  return "";
}

/** The first day of the next period (when the numbers next start again), or null for never. */
export function nextStart(reset: Reset | string, date: string): string | null {
  const { year, month } = parts(date);
  if (reset === "yearly") return `${String(year + 1).padStart(4, "0")}-01-01`;
  if (reset === "monthly") return month === 12 ? `${String(year + 1).padStart(4, "0")}-01-01` : `${String(year).padStart(4, "0")}-${String(month + 1).padStart(2, "0")}-01`;
  return null;
}

export type PatternProblem = { field: "prefix" | "suffix" | "padding" | "reset" | "perBranch"; code: string; args?: (string | number)[] };

function checkAffix(problems: PatternProblem[], field: "prefix" | "suffix", text: string) {
  if (text.length > maxAffixLength) {
    problems.push({ field, code: "maxLength", args: [maxAffixLength] });
    return;
  }
  const literal = text.replace(tokenPattern, "");
  if (literal.includes("{") || literal.includes("}")) {
    problems.push({ field, code: "numberingToken" });
    return;
  }
  if (!literalPattern.test(literal)) problems.push({ field, code: "numberingCharacters" });
}

/**
 * A year typed as text in a prefix or suffix (owner rule 8), as the server finds it (NumberPattern.LiteralYear):
 * a whole run of digits outside the tokens that is four digits from 1900 to 2199, two digits that are
 * today's year, the year before or the year after, or such two digits followed by a month 01 to 12.
 */
export function literalYear(prefix: string, suffix: string, today: string): { field: "prefix" | "suffix"; text: string } | null {
  const year = parts(today).year;
  const near = (two: string) => [year - 1, year, year + 1].some((y) => y % 100 === Number.parseInt(two, 10));
  const typed = (run: string) =>
    run.length === 2 ? near(run) : run.length === 4 ? /^(19|20|21)/.test(run) || (near(run.slice(0, 2)) && Number.parseInt(run.slice(2), 10) >= 1 && Number.parseInt(run.slice(2), 10) <= 12) : false;
  for (const [field, text] of [["prefix", prefix], ["suffix", suffix]] as const) {
    for (const literal of text.split(tokenPattern)) {
      for (const run of literal.match(/[0-9]+/g) ?? []) if (typed(run)) return { field, text: run };
    }
  }
  return null;
}

/** Every problem with a pattern, in the server's order. A sequence the whole workspace shares has no branch. */
export function checkPattern(prefix: string, suffix: string, padding: number | null, reset: string, perBranch: boolean, workspace = false): PatternProblem[] {
  const problems: PatternProblem[] = [];
  checkAffix(problems, "prefix", prefix);
  checkAffix(problems, "suffix", suffix);
  if (padding === null || !Number.isInteger(padding) || padding < minPadding || padding > maxPadding) {
    problems.push({ field: "padding", code: "numberingPadding", args: [minPadding, maxPadding] });
  }
  if (!(resets() as string[]).includes(reset)) problems.push({ field: "reset", code: "numberingReset" });
  const text = prefix + suffix;
  const hasYear = text.includes("{YYYY}") || text.includes("{YY}");
  if (reset === "yearly" && !hasYear) problems.push({ field: "reset", code: "numberingYearlyNeedsYear" });
  if (reset === "monthly" && (!hasYear || !text.includes("{MM}"))) problems.push({ field: "reset", code: "numberingMonthlyNeedsMonth" });
  if (workspace && (perBranch || text.includes("{BRANCH}"))) {
    // On the field that holds the branch token (the form of such a sequence has no per-branch switch).
    problems.push({ field: prefix.includes("{BRANCH}") ? "prefix" : suffix.includes("{BRANCH}") ? "suffix" : "perBranch", code: "numberingWorkspaceNoBranch" });
    return problems;
  }
  if (perBranch && !text.includes("{BRANCH}")) problems.push({ field: "perBranch", code: "numberingPerBranchNeedsBranch" });
  if (!perBranch && text.includes("{BRANCH}")) problems.push({ field: "perBranch", code: "numberingBranchNeedsPerBranch" });
  return problems;
}
