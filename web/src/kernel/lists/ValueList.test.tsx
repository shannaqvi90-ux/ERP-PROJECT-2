import { afterEach, describe, expect, it, vi } from "vitest";
import { I18nProvider } from "../i18n";
import { render, settle, type Rendered } from "../../test/render";
import { ValueList } from "./ValueList";

// Widths on a canvas do not exist in jsdom: every character is 7px here, and the cell is as wide as
// the test says.
vi.mock("../overflowTitles", async (original) => ({
  ...(await original<typeof import("../overflowTitles")>()),
  textWidth: (text: string) => [...text].length * 7,
}));

const roles = ["Staff", "Company manager (ALN-DXB)", "Read-only (ALN-FZE)"];

async function cell(width: number, language: "en" | "ar" = "en"): Promise<Rendered> {
  const original = Object.getOwnPropertyDescriptor(HTMLElement.prototype, "clientWidth")!;
  Object.defineProperty(HTMLElement.prototype, "clientWidth", {
    configurable: true,
    get(this: HTMLElement) {
      return this.tagName === "TD" ? width : 0;
    },
  });
  try {
    const view = await render(
      <I18nProvider initial={language}>
        <table>
          <tbody>
            <tr>
              <td>
                <ValueList values={roles} separator={language === "ar" ? "، " : ", "} />
              </td>
            </tr>
          </tbody>
        </table>
      </I18nProvider>,
    );
    await settle();
    return view;
  } finally {
    Object.defineProperty(HTMLElement.prototype, "clientWidth", original);
  }
}

describe("a list cell of several values (a user's roles)", () => {
  let view: Rendered | undefined;
  afterEach(() => view?.unmount());

  it("shows every value when they fit, with no count and no title of its own", async () => {
    view = await cell(400);
    const box = view.container.querySelector<HTMLElement>(".list-values")!;
    expect(box.textContent).toBe("Staff, Company manager (ALN-DXB), Read-only (ALN-FZE)");
    expect(box.querySelector(".list-values-more")).toBeNull();
    expect(box.title).toBe("");
  });

  it("shows the values that fit whole and counts the others, never a value cut in the middle; the title and the count's label name them all", async () => {
    // 53 characters (371px) in 250px: "Staff, Company manager (ALN-DXB)" (224px) and "+1" (14px, a gap of
    // 0.35em of jsdom's 16px font and its 6px padding) fit.
    view = await cell(250);
    const box = view.container.querySelector<HTMLElement>(".list-values")!;
    expect(box.querySelector(".list-values-text")!.firstChild!.textContent).toBe("Staff, Company manager (ALN-DXB)");
    // The others wait in the cell for paper (lists.css shows them only in print).
    expect(box.querySelector(".list-values-rest")!.textContent).toBe(", Read-only (ALN-FZE)");
    expect(box.querySelector(".list-values-more")!.textContent).toBe("+1");
    expect(box.querySelector(".list-values-more")!.getAttribute("aria-label")).toBe("and 1 more: Read-only (ALN-FZE)");
    expect(box.title).toBe(roles.join(", "));
    // What the list is told: every value whole, and at the least the first value and the count of the others.
    expect(Number(box.dataset.need)).toBe(371);
    expect(Number(box.dataset.needLeast)).toBe(Math.ceil(35 + 14 + 16 * 0.35 + 6));
  });

  it("keeps at least the first value, with the count of the rest, however narrow the column", async () => {
    view = await cell(60);
    const box = view.container.querySelector<HTMLElement>(".list-values")!;
    expect(box.querySelector(".list-values-text")!.firstChild!.textContent).toBe("Staff");
    expect(box.querySelector(".list-values-more")!.textContent).toBe("+2");
  });

  it("counts in Arabic with the Arabic separator and an Arabic label", async () => {
    // "+1 آخر" is wider than "+1": 290px holds the first two roles and the Arabic count.
    view = await cell(290, "ar");
    const box = view.container.querySelector<HTMLElement>(".list-values")!;
    expect(box.querySelector(".list-values-text")!.firstChild!.textContent).toBe("Staff، Company manager (ALN-DXB)");
    expect(box.querySelector(".list-values-more")!.textContent).toMatch(/^\+1 آخر$/);
    expect(box.querySelector(".list-values-more")!.getAttribute("aria-label")).toMatch(/^و.*: Read-only \(ALN-FZE\)$/);
    expect(box.title).toBe(roles.join("، "));
  });
});
