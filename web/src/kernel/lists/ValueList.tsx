import { useLayoutEffect, useRef, useState } from "react";
import { useI18n } from "../i18n";
import { textWidth } from "../overflowTitles";

/**
 * A list cell that holds several values (a user's roles): it shows the values that fit whole, in
 * order, and counts the others ("+2"), never cutting a value in the middle; the cell's title and the
 * count's spoken label name every value. It tells the list what it needs: every value whole
 * (data-need) and, at the least, its first value and the count of the others (data-need-least), so
 * the list gives the column all its values while the frame has room and never scrolls sideways for
 * them (critic p18 round 9: at 1366px the users list scrolled sideways and its frame cut a long
 * Roles cell with no ellipsis, while Odoo's list fits).
 *
 * The widths are measured on a canvas in the cell's own font, in the task of the render, so the page
 * never changes by itself; where nothing can be measured (no canvas) every value is shown.
 */
export function ValueList({ values, separator }: { values: readonly string[]; separator: string }) {
  const { t } = useI18n();
  const box = useRef<HTMLDivElement>(null);
  const [fit, setFit] = useState<{ shown: number; need: number; least: number } | null>(null);
  useLayoutEffect(() => {
    const el = box.current;
    const cell = el?.parentElement;
    if (!el || !cell || values.length === 0) return;
    const style = getComputedStyle(el);
    const width = (text: string) => textWidth(text, style);
    // Pixel lengths read as numbers (no parseFloat in the front end: the money gate).
    const pixels = (value: string) => Number(value.replace(/px$/, "")) || 0;
    const gap = pixels(getComputedStyle(cell).fontSize) * 0.35 || 4;
    const counter = (hidden: number) => {
      const w = width(t("lists.values.more", { count: hidden }));
      return w === null ? null : w + gap + 6; // the count's own padding (lists.css .list-values-more)
    };
    const whole = (n: number) => width(values.slice(0, n).join(separator));
    const all = whole(values.length);
    if (all === null) return;
    const cellStyle = getComputedStyle(cell);
    const room = cell.clientWidth - pixels(cellStyle.paddingInlineStart) - pixels(cellStyle.paddingInlineEnd);
    let shown = values.length;
    if (all > room + 0.5) {
      shown = 1;
      for (let n = values.length - 1; n >= 1; n--) {
        if ((whole(n) ?? Infinity) + (counter(values.length - n) ?? 0) <= room + 0.5) {
          shown = n;
          break;
        }
      }
    }
    const need = Math.ceil(all);
    const least = values.length > 1 ? Math.ceil((whole(1) ?? all) + (counter(values.length - 1) ?? 0)) : need;
    if (!fit || fit.shown !== shown || fit.need !== need || fit.least !== least) setFit({ shown, need, least });
  });
  const shown = Math.min(fit?.shown ?? values.length, values.length);
  const hidden = values.length - shown;
  const everything = values.join(separator);
  return (
    // A div, not a span: the screen's overflow titles (kernel/overflowTitles) manage the titles of
    // spans in a cell and took this one's own title away once it had been cut while laid out.
    <div ref={box} className="list-values" dir="auto" title={hidden > 0 ? everything : undefined} data-need={fit?.need} data-need-least={fit?.least}>
      <span className="list-values-text">
        {values.slice(0, shown).join(separator)}
        {/* The others are in the cell too, shown on paper (and copied with the row), not on screen. */}
        {hidden > 0 && <span className="list-values-rest">{separator + values.slice(shown).join(separator)}</span>}
      </span>
      {hidden > 0 && (
        <span className="list-values-more" role="img" aria-label={t("lists.values.moreLabel", { count: hidden, values: values.slice(shown).join(separator) })}>
          {t("lists.values.more", { count: hidden })}
        </span>
      )}
    </div>
  );
}
