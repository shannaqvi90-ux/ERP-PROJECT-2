/**
 * Which of a list's columns are shown while a record is open beside it. The list keeps every
 * column it can show whole, in the user's order, and the rest wait behind a marker at the row's
 * end that names them (critic p04 round 10: with a record open the Arabic users grid ran past its
 * frame, so its leftmost columns, the end of a right-to-left row, were cut without an ellipsis and
 * the Roles column could not be seen at all). Nothing is hidden from the view itself: the user's
 * columns, saved views, copies and exports are unchanged, and closing the record or giving the list
 * room brings the columns back.
 */

/** Width of the marker's column, in rem (lists.css .list-more). */
export const moreColumnRem = 3;

/**
 * How many of the columns (their minimum widths in pixels, in order) fit whole in `available`
 * pixels after the leading `fixed` pixels (the selection column); when some do not, the marker's
 * `marker` pixels are kept for it. At least one column is always shown. An unknown width (0: no
 * layout yet) shows every column.
 */
export function shownColumns(minimums: readonly number[], available: number, fixed: number, marker: number): number {
  if (!(available > 0)) return minimums.length;
  const all = fixed + minimums.reduce((sum, w) => sum + w, 0);
  if (all <= available + 0.5) return minimums.length;
  let used = fixed + marker;
  let count = 0;
  for (const width of minimums) {
    if (used + width > available + 0.5) break;
    used += width;
    count++;
  }
  return Math.max(1, Math.min(count, minimums.length));
}

/**
 * Column minimums (in rem) that fit `available` rem without a record open. A column's minimum is
 * partly a guess by type (10rem for any text, 6.5rem for a number) and partly what it needs: its
 * header and the values measured on screen (`tight`). Where the minimums together are wider than
 * the frame, every column gives up the same part of its guess, just enough to fit, and never goes
 * under its need (critic p18 round 7: at 1366px Document numbering scrolled sideways while a
 * one-digit column held 8rem).
 *
 * When even the needs do not fit, `floors` (when given) says how far each column may go under its
 * need: a value of fixed shape (a date, an amount) keeps its need (floor = need), while free text
 * (a name, an e-mail, a list of roles) may be cut at its end with an ellipsis, never under its
 * floor (its header and a few words). The longest free text gives up room first, down to one level
 * shared by every cut column, so as few values as possible are cut and none by more than it must
 * (critic p18 round 9: at 1366px the users list scrolled sideways and its frame cut a long Roles
 * cell with no ellipsis, while Odoo's list fits). The columns then fill the frame exactly. Only
 * when even the floors are wider than the frame are the floors kept, and the list scrolls.
 * Without `floors` the needs are kept and the list scrolls. An unknown width (0: no layout yet)
 * keeps the minimums.
 */
export function fitColumns(minimums: readonly number[], tight: readonly number[], available: number, floors?: readonly number[]): number[] {
  if (!(available > 0)) return [...minimums];
  const total = minimums.reduce((sum, m) => sum + m, 0);
  if (total <= available) return [...minimums];
  const need = minimums.map((m, i) => Math.min(m, tight[i] ?? m));
  const needTotal = need.reduce((sum, m) => sum + m, 0);
  if (needTotal >= available || total === needTotal) {
    if (!floors || needTotal <= available) return need;
    return capFreeText(need, need.map((m, i) => Math.min(m, floors[i] ?? m)), available);
  }
  const keep = (available - needTotal) / (total - needTotal);
  return need.map((m, i) => Math.floor((m + keep * (minimums[i]! - m)) * 100) / 100);
}

/**
 * Widths that fit `available` by cutting the widest columns to one shared level: each column keeps
 * the smaller of its need and the level, and never less than its floor. The level is the highest
 * at which the columns fit; the floors are kept when even they do not.
 */
function capFreeText(need: readonly number[], floor: readonly number[], available: number): number[] {
  const width = (level: number) => need.map((n, i) => Math.max(floor[i]!, Math.min(n, level)));
  const sum = (widths: readonly number[]) => widths.reduce((s, w) => s + w, 0);
  const floorTotal = sum(floor);
  if (floorTotal >= available) return [...floor];
  let low = 0;
  let high = Math.max(...need);
  for (let step = 0; step < 40; step++) {
    const middle = (low + high) / 2;
    if (sum(width(middle)) <= available) low = middle;
    else high = middle;
  }
  return width(low).map((w) => Math.floor(w * 100) / 100);
}
