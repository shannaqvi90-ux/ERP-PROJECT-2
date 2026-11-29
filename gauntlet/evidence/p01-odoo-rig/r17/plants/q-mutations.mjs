// Critic p01 r17: my own mutations of the round-17 code, run with the harness's own mutation runner
// (control run unmutated first; a mutation is caught only when a test that passed unmutated fails).
// Usage: node q-mutations.mjs <clone>/gauntlet/compare
import path from 'node:path';
const harness = process.argv[2];
const { MUTATIONS, runMutations } = await import(path.join(harness, 'scripts', 'mutations.mjs'));
MUTATIONS.length = 0;
MUTATIONS.push(
  ['Q1', 'settle() after the shot is a no-op (page work the shot sets off runs after it)', 'lib/blind.mjs',
   "export async function settle(page) {\n", "export async function settle(page) {\n  return;\n", 'test/blind.test.mjs', ''],
  ['Q1s', 'Q1 judged by the real-browser screen-causes tests', 'lib/blind.mjs',
   "export async function settle(page) {\n", "export async function settle(page) {\n  return;\n", 'test/screen-causes.test.mjs', ''],
  ['Q2', 'light rule found only when its attribute value is quoted (a minified build drops the quotes)', 'lib/blind.mjs',
   `\\[data-theme=["']?light["']?\\]`, `\\[data-theme=["']light["']\\]`, 'test/blind.test.mjs', ''],
  ['Q3', 'light look applied with no !important and on :root only', 'lib/blind.mjs',
   "decls.push(`${name}:${r.style.getPropertyValue(name)} !important`)", "decls.push(`${name}:${r.style.getPropertyValue(name)}`)", 'test/blind.test.mjs', ''],
  ['Q4', 'a not-built task section is not kept on the review page', 'lib/review.mjs',
   "keep(kept, cmp.task, `<section><h2>${esc(cmp.task)}</h2><p class=\"empty\">", "void (kept, cmp.task, `<section><h2>${esc(cmp.task)}</h2><p class=\"empty\">", 'test/blind.test.mjs', ''],
  ['Q5', 'review page shows only the sections of this call (kept ones ignored) but still writes them', 'lib/review.mjs',
   "for (const f of fs.readdirSync(kept).sort()) sections.push(", "for (const f of fs.readdirSync(kept).sort().filter(f => comparisons.some(c => f.startsWith(c.cmp.task)))) sections.push(", 'test/blind.test.mjs', ''],
  ['Q6', 'a light rule inside a selector list with another selector is skipped', 'lib/blind.mjs',
   "(,|$)/.test(r.selectorText)", "$/.test(r.selectorText)", 'test/blind.test.mjs', ''],
  ['Q7', 'the light look only when <html> says dark (an unthemed dark document left dark)', 'lib/blind.mjs',
   "if (theme && theme !== 'light') {", "if (theme && theme !== 'light' && theme !== 'hc') {", 'test/blind.test.mjs', ''],
);
const missed = runMutations([]);
console.log(`missed ${missed} of ${MUTATIONS.length}`);
