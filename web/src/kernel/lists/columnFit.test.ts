import { describe, expect, it } from "vitest";
import { fitColumns, shownColumns } from "./columnFit";

describe("columns shown beside an open record", () => {
  const minimums = [140, 140, 110, 95, 140, 100]; // name, e-mail, language, status, last sign-in, roles

  it("shows every column when they all fit whole, with no room kept for the marker", () => {
    expect(shownColumns(minimums, 32 + 725, 32, 42)).toBe(6);
    expect(shownColumns(minimums, 2000, 32, 42)).toBe(6);
  });

  it("keeps the leading columns that fit whole and the marker's room, in the user's order", () => {
    // 740 px, 17 short of all six (757): 32 + 42 + 140 + 140 + 110 + 95 + 140 = 699 fits, the
    // roles column (100) does not.
    expect(shownColumns(minimums, 740, 32, 42)).toBe(5);
    // 600 px: 32 + 42 + 140 + 140 + 110 + 95 = 559; the last sign-in column would end at 699.
    expect(shownColumns(minimums, 600, 32, 42)).toBe(4);
    // Exactly the room of four columns and the marker.
    expect(shownColumns(minimums, 559, 32, 42)).toBe(4);
    expect(shownColumns(minimums, 558, 32, 42)).toBe(3);
  });

  it("always shows the first column, and every column before layout", () => {
    expect(shownColumns(minimums, 100, 32, 42)).toBe(1);
    expect(shownColumns(minimums, 0, 32, 42)).toBe(6);
    expect(shownColumns([], 500, 32, 42)).toBe(0);
  });
});

describe("columns fitted to the frame without a record open", () => {
  it("keeps the minimums when they fit, or when the frame is not laid out", () => {
    expect(fitColumns([10, 6.5, 9], [5, 4, 6], 40)).toEqual([10, 6.5, 9]);
    expect(fitColumns([10, 6.5, 9], [5, 4, 6], 0)).toEqual([10, 6.5, 9]);
  });

  it("takes the same part of every column's guess, just enough to fit, never under a column's need", () => {
    // Guesses over needs: 5 + 2.5 + 3 = 10.5; 3.5rem too wide, so each column keeps 7/10.5 of its guess.
    const fitted = fitColumns([10, 6.5, 9], [5, 4, 6], 22);
    expect(fitted.reduce((s, m) => s + m, 0)).toBeLessThanOrEqual(22);
    expect(fitted.reduce((s, m) => s + m, 0)).toBeGreaterThan(21.9);
    fitted.forEach((m, i) => expect(m).toBeGreaterThanOrEqual([5, 4, 6][i]!));
    // A one-digit number column gives up its guess as the text columns do.
    expect(fitted[1]).toBeLessThan(6.5);
  });

  it("keeps every column's need when even the needs do not fit (the list then scrolls)", () => {
    expect(fitColumns([10, 6.5, 9], [5, 4, 6], 12)).toEqual([5, 4, 6]);
  });

  it("never widens a column past its minimum when its need is larger", () => {
    expect(fitColumns([10, 6.5], [12, 4], 15)).toEqual([10, 5]);
  });

  // Critic p18 round 9: at 1366px the users list needed 1160px in a 1144px frame (name 178, e-mail
  // 275, language 100, status 79, last sign-in 144, roles 355 and the 36px check box), so it scrolled
  // sideways and the frame cut a long Roles cell with no ellipsis.
  const users = { need: [178, 275, 100, 79, 144, 355].map((px) => px / 16), floors: [8, 8, 6.25, 79 / 16, 9, 8] };
  const frame = 1144 / 16 - 2.25;

  it("never lays the columns out wider than the frame while the floors fit: the longest free text gives up room", () => {
    const fitted = fitColumns(users.need, users.need, frame, users.floors);
    const sum = fitted.reduce((s, m) => s + m, 0);
    expect(sum).toBeLessThanOrEqual(frame);
    expect(sum).toBeGreaterThan(frame - 0.1);
    // Only the Roles column (the widest) is cut, by what the frame lacks; every other column is whole.
    fitted.slice(0, 5).forEach((m, i) => expect(m).toBeCloseTo(users.need[i]!, 1));
    expect(fitted[5]).toBeLessThan(users.need[5]!);
    expect(fitted[5]).toBeGreaterThan(users.need[5]! - 1.6);
  });

  it("cuts the widest free-text columns to one shared level, never under a floor, and keeps fixed shapes whole", () => {
    // Two long text columns (30 and 25rem) and a date (9rem, floor = need) in 50rem: both texts are cut to 20.5rem.
    const fitted = fitColumns([30, 25, 9], [30, 25, 9], 50, [8, 8, 9]);
    expect(fitted[2]).toBe(9);
    expect(fitted[0]).toBeCloseTo(20.5, 1);
    expect(fitted[1]).toBeCloseTo(20.5, 1);
    // Tighter still: the texts stop at their floors and the list scrolls (the floors are kept).
    expect(fitColumns([30, 25, 9], [30, 25, 9], 20, [8, 8, 9])).toEqual([8, 8, 9]);
    // A column whose need is under the level keeps its need.
    const some = fitColumns([30, 6, 9], [30, 6, 9], 40, [8, 6, 9]);
    expect(some[0]).toBeCloseTo(25, 1);
    expect(some.slice(1)).toEqual([6, 9]);
  });

  it("gives back room a column holds over its need before cutting anything", () => {
    // Guess 16rem over a need of 10, a text needing 30 (guessed 30): 46 in 40 fits by giving up the guess, nothing cut.
    const fitted = fitColumns([16, 30], [10, 30], 40, [8, 8]);
    expect(fitted[1]).toBe(30);
    expect(fitted[0]).toBeGreaterThanOrEqual(10);
    expect(fitted.reduce((s, m) => s + m, 0)).toBeLessThanOrEqual(40);
  });
});
