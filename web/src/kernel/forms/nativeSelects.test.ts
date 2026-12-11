import { readdirSync, readFileSync, statSync } from "node:fs";
import { join, relative, resolve } from "node:path";
import { describe, expect, it } from "vitest";

/**
 * Direction G (owner, needs-human #52): every drop-down is drawn by the product (SearchSelect: search
 * in either language, right to left, long names titled), never by the browser. Critic p18 round 9
 * found five browser drop-downs left: the list filter's Condition, the user form's company, role and
 * "Starts work in", and the branch line's Emirate. A new <select> in a screen fails here; only
 * SearchSelect's own hidden select is reviewed below. p14-import-export r9 drew the import column
 * mapping with SearchSelect, so its review was removed.
 */
const src = resolve(__dirname, "../..");

const reviewed: Record<string, [count: number, reason: string]> = {
  // SearchSelect's own hidden select carries the name and value for forms and assistive tools.
  "kernel/forms/SearchSelect.tsx": [1, "the product's drop-down: a hidden select beside the drawn list"],
};

function sources(dir: string): string[] {
  const found: string[] = [];
  for (const name of readdirSync(dir)) {
    const path = join(dir, name);
    if (statSync(path).isDirectory()) found.push(...sources(path));
    else if (name.endsWith(".tsx") && !name.endsWith(".test.tsx")) found.push(path);
  }
  return found;
}

describe("drop-downs are drawn by the product", () => {
  it("no screen renders a browser <select> outside SearchSelect", () => {
    const found: string[] = [];
    for (const file of sources(src)) {
      const text = readFileSync(file, "utf8");
      const count = (text.match(/<select[\s>]/g) ?? []).length;
      const name = relative(src, file).replace(/\\/g, "/");
      if (count > 0 && !(name in reviewed)) found.push(`${name}: ${count} <select>`);
    }
    expect(found).toEqual([]);
  });

  it("each reviewed file renders no more selects than reviewed (a stale review is removed)", () => {
    for (const [name, [count]] of Object.entries(reviewed)) {
      const text = readFileSync(join(src, name), "utf8");
      expect((text.match(/<select[\s>]/g) ?? []).length, name).toBe(count);
    }
  });
});
