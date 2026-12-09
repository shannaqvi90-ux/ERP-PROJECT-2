import { act } from "react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { I18nProvider } from "../i18n";
import { mockFetch, render, setInput, settle, type Rendered } from "../../test/render";
import { ListView, searchKeyIsGoTo, valueRoom } from "./ListView";
import { ShortcutProvider } from "../shortcuts";
import type { ListDefinition, Row } from "./model";

let view: Rendered | undefined;

const definition: ListDefinition = {
  key: "identity.users",
  labelKey: "identity.users.title",
  endpoint: "/api/identity/users",
  columns: [
    { key: "displayName", labelKey: "identity.users.name", type: "text", sortable: true, filterable: true, groupable: false, aggregate: false, hidden: false, choices: [], operators: ["eq", "ne", "contains", "startsWith", "endsWith", "in", "isNull", "isNotNull"] },
    { key: "email", labelKey: "identity.users.email", type: "text", sortable: true, filterable: true, groupable: false, aggregate: false, hidden: false, choices: [], operators: ["eq", "contains"] },
    { key: "language", labelKey: "identity.users.language", type: "choice", sortable: false, filterable: true, groupable: true, aggregate: false, hidden: false, choices: [{ value: "en", labelKey: "identity.language.en" }, { value: "ar", labelKey: "identity.language.ar" }], operators: ["eq", "in"] },
  ],
  searchFields: ["displayName", "email"],
  defaultSort: "displayName",
  presets: [{ key: "arabic", labelKey: "identity.users.view.active", filter: "language eq 'ar'", sort: null, groupBy: null }],
  canShare: true,
  maxTake: 200,
};

const people: Row[] = Array.from({ length: 30 }, (_, i) => ({
  id: `00000000-0000-7000-8000-${String(i).padStart(12, "0")}`,
  displayName: i === 7 ? "Shamma Waleed Al Romaithi" : `Person ${i}`,
  email: `person${i}@alnoor.example`,
  language: i % 3 === 0 ? "ar" : "en",
}));

/** What the server answers about saved views: whether the caller may share, and its views. */
type ServeOptions = { canShare?: boolean; views?: unknown[] };

function serve(calls: { method: string; url: string; body: unknown }[] = [], options: ServeOptions = {}) {
  return mockFetch((method, url, body) => {
    calls.push({ method, url, body });
    const parsed = new URL(url, "http://localhost");
    if (parsed.pathname.endsWith("/definition")) return { status: 200, body: { ...definition, canShare: options.canShare ?? definition.canShare } };
    if (parsed.pathname.endsWith("/views") && method === "GET") return { status: 200, body: { items: options.views ?? [], total: options.views?.length ?? 0 } };
    if (parsed.pathname.endsWith("/views") && method === "POST") {
      return { status: 201, body: { id: "v1", listKey: "identity.users", name: (body as { name: string }).name, isShared: false, isDefault: false, isMine: true, columns: [], sort: null, filter: null, search: null, groupBy: null, updatedAt: "", version: 1 } };
    }
    if (parsed.pathname === "/api/identity/users") {
      const search = (parsed.searchParams.get("search") ?? "").toLowerCase();
      const rows = people.filter((p) => search.split(" ").every((w) => String(p.displayName).toLowerCase().includes(w)));
      const group = parsed.searchParams.get("groupBy");
      return {
        status: 200,
        body: {
          items: rows.slice(0, Number(parsed.searchParams.get("take") ?? 50)),
          total: rows.length,
          next: null,
          groups: group ? [{ key: "ar", count: 10, totals: null }, { key: "en", count: 20, totals: null }] : null,
          // Like the server: a search without a sort is ranked (these searches are never too broad).
          ranked: search !== "" && !parsed.searchParams.has("sort"),
        },
      };
    }
    return { status: 404, body: { title: "not found" } };
  });
}

async function wait(ms: number) {
  await act(async () => {
    await new Promise((resolve) => setTimeout(resolve, ms));
  });
}

beforeEach(() => {
  window.history.replaceState(null, "", "/identity/users");
});

afterEach(() => view?.unmount());

async function show() {
  view = await render(
    <I18nProvider initial="en">
      <ListView listKey="identity.users" titleKey="identity.users.title" countKey="identity.users.count" searchPlaceholderKey="identity.users.search" />
    </I18nProvider>,
  );
  await settle();
  await settle();
  return view;
}

const param = (url: string, name: string) => new URL(url, "http://localhost").searchParams.get(name);

const grid = () => document.querySelector<HTMLElement>("[role=grid]")!;
const key = async (target: Element, k: string, init: KeyboardEventInit = {}) =>
  act(async () => {
    target.dispatchEvent(new KeyboardEvent("keydown", { key: k, bubbles: true, ...init }));
  });

describe("list view", () => {
  it("shows the first rows with their count and puts the cursor in the search box", async () => {
    const calls: { method: string; url: string; body: unknown }[] = [];
    serve(calls);
    const v = await show();
    await wait(5);
    expect(v.container.textContent).toContain("30 users");
    expect(v.container.querySelectorAll("[role=row][aria-rowindex]").length).toBeGreaterThan(10);
    expect(document.activeElement?.getAttribute("type")).toBe("search");
    const list = calls.find((c) => c.url.startsWith("/api/identity/users?"))!;
    expect(new URL(list.url, "http://x").searchParams.get("sort")).toBe("displayName");
    expect(grid().getAttribute("aria-rowcount")).toBe("31");
  });

  it("gives each column room for its header and keeps the full label as the sort button's title", async () => {
    serve();
    const v = await show();
    const header = v.container.querySelector<HTMLElement>("tr.list-header")!;
    // "Language" (8 characters) needs more than a choice column's 6.5rem; the text columns keep 10rem.
    expect(header.style.gridTemplateColumns).toBe("2.25rem minmax(10rem, 1.4fr) minmax(10rem, 1.4fr) minmax(7.73rem, 0.7fr)");
    const sort = [...header.querySelectorAll<HTMLButtonElement>(".list-sort")].find((b) => b.textContent?.startsWith("E-mail"))!;
    expect(sort.title.split("\n")[0]).toBe("E-mail");
    expect(sort.querySelector(".list-sort-label")?.textContent).toBe("E-mail");
  });

  it("gives a column marked wide more room and one marked narrow less than its type would (a legal name, a code)", async () => {
    const original = definition.columns;
    definition.columns = [{ ...original[0]!, width: "wide" }, { ...original[1]!, width: "narrow" }, original[2]!];
    try {
      serve();
      const v = await show();
      const header = v.container.querySelector<HTMLElement>("tr.list-header")!;
      // The narrow column still keeps room for its header ("E-mail": 6.61rem over the 6rem minimum).
      expect(header.style.gridTemplateColumns).toBe("2.25rem minmax(14rem, 2.2fr) minmax(6.61rem, 0.6fr) minmax(7.73rem, 0.7fr)");
    } finally {
      definition.columns = original;
    }
  });

  it("gives every text value a box of its own direction, so a value that does not fit is cut at its own end", async () => {
    serve();
    const v = await show();
    await wait(5);
    const boxes = [...v.container.querySelectorAll<HTMLElement>("[role=gridcell] .list-text")];
    expect(boxes.length).toBeGreaterThan(10);
    expect(boxes.every((b) => b.getAttribute("dir") === "auto")).toBe(true);
  });

  it("searches as the user types and opens the only match with Enter", async () => {
    const calls: { method: string; url: string; body: unknown }[] = [];
    serve(calls);
    const v = await show();
    const search = v.container.querySelector<HTMLInputElement>("input[type=search]")!;
    setInput(search, "shamma romaithi");
    await key(search, "Enter");
    await wait(250);
    await settle();
    expect(calls.some((c) => c.url.includes("search=shamma+romaithi"))).toBe(true);
    const panel = v.container.querySelector("[role=region].list-record");
    expect(panel?.textContent).toContain("Shamma Waleed Al Romaithi");
    // The open record has its own address: the screen's path and the record's id.
    expect(window.location.pathname).toMatch(/^\/identity\/users\/[0-9a-f-]{36}$/);
    expect(window.location.search).toBe("?q=shamma+romaithi");
    await key(panel!, "Escape");
    expect(v.container.querySelector(".list-record")).toBeNull();
    expect(window.location.pathname).toBe("/identity/users");
  });

  it("keeps the cursor in the search box on '/', the status bar's search key, instead of typing it first", async () => {
    serve();
    const v = await show();
    const search = v.container.querySelector<HTMLInputElement>("input[type=search]")!;
    const slash = () => {
      const event = new KeyboardEvent("keydown", { key: "/", bubbles: true, cancelable: true });
      act(() => {
        search.dispatchEvent(event);
      });
      return event.defaultPrevented;
    };
    // Empty: "/" goes to the search box, where the cursor already is; nothing is typed.
    expect(slash()).toBe(true);
    expect(document.activeElement).toBe(search);
    // A search whose whole text is selected (it would be replaced): the same.
    setInput(search, "accountant");
    search.setSelectionRange(0, search.value.length);
    expect(slash()).toBe(true);
    // Inside a search being typed, "/" is text ("22/10").
    setInput(search, "22");
    search.setSelectionRange(2, 2);
    expect(slash()).toBe(false);
    expect(searchKeyIsGoTo({ value: "", selectionStart: 0, selectionEnd: 0 })).toBe(true);
    expect(searchKeyIsGoTo({ value: "ab", selectionStart: 0, selectionEnd: 2 })).toBe(true);
    expect(searchKeyIsGoTo({ value: "ab", selectionStart: 2, selectionEnd: 2 })).toBe(false);
  });

  it("closes an open record with Escape wherever the focus is on the page", async () => {
    const calls: { method: string; url: string; body: unknown }[] = [];
    serve(calls);
    const v = await show();
    const search = v.container.querySelector<HTMLInputElement>("input[type=search]")!;
    setInput(search, "shamma romaithi");
    await key(search, "Enter");
    await wait(250);
    await settle();
    expect(v.container.querySelector("[role=region].list-record")).not.toBeNull();
    (document.activeElement as HTMLElement | null)?.blur();
    await key(document.body, "Escape");
    expect(v.container.querySelector(".list-record")).toBeNull();
    expect(window.location.pathname).toBe("/identity/users");
  });

  it("lists a search best match first and opens the best match with Enter", async () => {
    const calls: { method: string; url: string; body: unknown }[] = [];
    serve(calls);
    const v = await show();
    const search = v.container.querySelector<HTMLInputElement>("input[type=search]")!;
    setInput(search, "person 1");
    await wait(250);
    await settle();
    const request = calls.filter((c) => c.url.startsWith("/api/identity/users?")).at(-1)!;
    expect(param(request.url, "search")).toBe("person 1");
    // No sort asked for: the server orders by relevance.
    expect(new URL(request.url, "http://x").searchParams.has("sort")).toBe(false);
    expect(v.container.textContent).toContain("12 users");
    expect(v.container.textContent).toContain("best match first");
    const top = v.container.querySelector(".list-row.is-tophit");
    expect(top?.textContent).toContain("Person 1");
    expect(v.container.querySelectorAll(".list-row.is-tophit").length).toBe(1);
    expect(v.container.querySelector("[aria-sort]")).toBeNull();
    await key(search, "Enter");
    await settle();
    const panel = v.container.querySelector("[role=region].list-record");
    expect(panel?.querySelector("h2")?.textContent).toBe("Person 1");
    // The open record is addressed by path (/identity/users/<id>), the search stays in the query.
    expect(window.location.pathname).toBe("/identity/users/00000000-0000-7000-8000-000000000001");
    expect(window.location.search).toBe("?q=person+1");
  });

  it("waits for a just-applied search's own rows before Enter opens the best match", async () => {
    // Found by the find-user health check (Ctrl+K > Users > name > Enter): the search was applied
    // and rendered, but its request had not started yet, so Enter acted on the previous query's
    // rows and only moved to the grid.
    serve();
    const v = await show();
    const search = v.container.querySelector<HTMLInputElement>("input[type=search]")!;
    setInput(search, "person");
    await wait(250);
    await settle();
    expect(v.container.querySelector(".list-row.is-tophit")).not.toBeNull();
    setInput(search, "person 1");
    const actEnvironment = (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT;
    (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = false;
    let pressed = false;
    // The moment the applied search is rendered (the previous query's best match is no longer
    // marked), before React has run its effects: press Enter right there.
    const observer = new MutationObserver(() => {
      if (pressed || v.container.querySelector(".list-row.is-tophit")) return;
      pressed = true;
      search.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true }));
    });
    observer.observe(v.container, { subtree: true, attributes: true, childList: true, characterData: true });
    try {
      await new Promise((resolve) => setTimeout(resolve, 400));
    } finally {
      observer.disconnect();
      (globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = actEnvironment;
    }
    await settle();
    expect(pressed).toBe(true);
    const panel = v.container.querySelector("[role=region].list-record");
    expect(panel?.querySelector("h2")?.textContent).toBe("Person 1");
    expect(window.location.pathname).toBe("/identity/users/00000000-0000-7000-8000-000000000001");
  });

  it("keeps the default order and Enter's usual meaning when the server did not rank a broad search", async () => {
    const calls: { method: string; url: string; body: unknown }[] = [];
    mockFetch((method, url, body) => {
      calls.push({ method, url, body });
      const parsed = new URL(url, "http://localhost");
      if (parsed.pathname.endsWith("/definition")) return { status: 200, body: definition };
      if (parsed.pathname.endsWith("/views")) return { status: 200, body: { items: [], total: 0 } };
      return { status: 200, body: { items: people.slice(0, 20), total: 20, next: null, groups: null, ranked: false } };
    });
    const v = await show();
    const search = v.container.querySelector<HTMLInputElement>("input[type=search]")!;
    setInput(search, "e");
    await wait(250);
    await settle();
    expect(v.container.querySelector(".list-row.is-tophit")).toBeNull();
    expect(v.container.textContent).not.toContain("best match first");
    await key(search, "Enter");
    await settle();
    expect(v.container.querySelector(".list-record")).toBeNull();
    expect(document.activeElement).toBe(grid());
  });

  it("keeps a sort chosen from the header while searching", async () => {
    const calls: { method: string; url: string; body: unknown }[] = [];
    serve(calls);
    const v = await show();
    const search = v.container.querySelector<HTMLInputElement>("input[type=search]")!;
    setInput(search, "person");
    await wait(250);
    await settle();
    const sortButton = [...v.container.querySelectorAll<HTMLButtonElement>(".list-sort")].find((b) => b.textContent?.startsWith("E-mail"))!;
    await act(async () => sortButton.click());
    await settle();
    const request = calls.filter((c) => c.url.startsWith("/api/identity/users?")).at(-1)!;
    expect(param(request.url, "search")).toBe("person");
    expect(param(request.url, "sort")).toBe("email");
    expect(v.container.querySelector(".list-row.is-tophit")).toBeNull();
    expect(v.container.textContent).not.toContain("best match first");
    expect(param(window.location.search, "sort")).toBe("email");
    // Enter in the search box now goes to the rows instead of opening the first.
    await key(search, "Enter");
    await settle();
    expect(v.container.querySelector(".list-record")).toBeNull();
    expect(document.activeElement).toBe(grid());
  });

  it("leaves Enter and Space on a column header's buttons to the buttons", async () => {
    serve();
    const v = await show();
    grid().focus();
    await key(grid(), "ArrowDown");
    const sortButton = [...v.container.querySelectorAll<HTMLButtonElement>(".list-sort")].find((b) => b.textContent?.startsWith("Name"))!;
    const menuButton = v.container.querySelector<HTMLButtonElement>("[aria-label='Options for the column E-mail']")!;
    for (const button of [sortButton, menuButton]) {
      button.focus();
      await key(button, "Enter");
      await key(button, " ");
      await key(button, "End");
      await settle();
      expect(window.location.search).not.toContain("open=");
      expect(v.container.querySelector(".list-record")).toBeNull();
      expect(v.container.textContent).not.toContain("selected");
      expect(grid().getAttribute("aria-activedescendant")).toMatch(/-row-1$/);
    }
  });

  it("gives every row and the header the same columns whatever their content", async () => {
    serve();
    const v = await show();
    const header = v.container.querySelector<HTMLElement>(".list-header")!;
    const rows = [...v.container.querySelectorAll<HTMLElement>(".list-row")];
    expect(rows.length).toBeGreaterThan(10);
    expect(header.style.gridTemplateColumns).not.toBe("");
    expect(header.style.minWidth).toMatch(/rem$/);
    for (const row of rows) {
      expect(row.style.gridTemplateColumns).toBe(header.style.gridTemplateColumns);
      expect(row.style.minWidth).toBe(header.style.minWidth);
    }
    expect(grid().style.minWidth).toBe(header.style.minWidth);
  });

  it("moves through rows with the keyboard, selects with Space and copies the selection", async () => {
    serve();
    const v = await show();
    grid().focus();
    await key(grid(), "ArrowDown");
    await key(grid(), "ArrowDown");
    expect(grid().getAttribute("aria-activedescendant")).toMatch(/-row-2$/);
    await key(grid(), " ");
    await key(grid(), "ArrowDown", { shiftKey: true });
    expect(v.container.textContent).toContain("2 selected");
    await key(grid(), "End");
    expect(grid().getAttribute("aria-activedescendant")).toMatch(/-row-29$/);
    await key(grid(), "Escape");
    expect(v.container.textContent).not.toContain("selected");
  });

  // Critic p06 round 3: right after Enter opened a record from the grid, Alt+PageDown did nothing
  // (the grid took it as PageDown). Alt keys belong to the application's shortcuts.
  it("leaves Alt+PageDown and Alt+PageUp to the open record's next and previous", async () => {
    serve();
    await show();
    grid().focus();
    await key(grid(), "ArrowDown");
    for (const k of ["PageDown", "PageUp"]) {
      const event = new KeyboardEvent("keydown", { key: k, code: k, altKey: true, bubbles: true, cancelable: true });
      await act(async () => {
        grid().dispatchEvent(event);
      });
      expect(event.defaultPrevented).toBe(false);
      expect(grid().getAttribute("aria-activedescendant")).toMatch(/-row-1$/);
    }
    await key(grid(), "PageDown");
    expect(grid().getAttribute("aria-activedescendant")).not.toMatch(/-row-1$/);
  });

  it("selects every row that matches, not only the loaded ones, and copies them page by page", async () => {
    const many: Row[] = Array.from({ length: 250 }, (_, i) => ({ id: `00000000-0000-7000-9000-${String(i).padStart(12, "0")}`, displayName: `Member ${i}`, email: `m${i}@alnoor.example`, language: "en" }));
    const calls: string[] = [];
    mockFetch((_method, url) => {
      calls.push(url);
      const parsed = new URL(url, "http://localhost");
      if (parsed.pathname.endsWith("/definition")) return { status: 200, body: definition };
      if (parsed.pathname.endsWith("/views")) return { status: 200, body: { items: [], total: 0 } };
      const take = Number(parsed.searchParams.get("take") ?? 50);
      const start = Number(parsed.searchParams.get("after") ?? parsed.searchParams.get("skip") ?? 0);
      const items = many.slice(start, start + take);
      return { status: 200, body: { items, total: many.length, next: start + take < many.length ? String(start + take) : null, groups: null } };
    });
    let copied = "";
    Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText: async (text: string) => { copied = text; } } });
    const v = await show();
    grid().focus();
    await key(grid(), "a", { ctrlKey: true });
    const loaded = Number(/(\d+) selected/.exec(v.container.textContent ?? "")?.[1]);
    expect(loaded).toBeGreaterThan(0);
    expect(loaded).toBeLessThan(250);
    const link = [...v.container.querySelectorAll<HTMLButtonElement>(".list-selectionbar button")].find((b) => b.textContent === "Select all 250 rows that match")!;
    expect(link).toBeTruthy();
    // Ctrl+A again does the same as the link.
    await key(grid(), "a", { ctrlKey: true });
    expect(v.container.querySelector(".list-selectionbar")?.textContent).toContain("All 250 matching rows selected");
    const before = calls.length;
    const copy = [...v.container.querySelectorAll<HTMLButtonElement>(".list-selectionbar button")].find((b) => b.textContent === "Copy")!;
    await act(async () => copy.click());
    await settle();
    expect(copied.split("\n").length).toBe(251);
    expect(copied).toContain("Member 249");
    expect(calls.slice(before).some((c) => param(c, "after") !== null)).toBe(true);
    expect(v.container.textContent).toContain("250 rows copied.");
    await key(grid(), "Escape");
    expect(v.container.querySelector(".list-selectionbar")).toBeNull();
  });

  it("sorts from the header and filters from the column menu", async () => {
    const calls: { method: string; url: string; body: unknown }[] = [];
    serve(calls);
    const v = await show();
    const sortButton = [...v.container.querySelectorAll<HTMLButtonElement>(".list-sort")].find((b) => b.textContent?.startsWith("E-mail"))!;
    await act(async () => sortButton.click());
    await settle();
    expect(calls.some((c) => param(c.url, "sort") === "email")).toBe(true);
    await act(async () => sortButton.click());
    await settle();
    expect(calls.some((c) => param(c.url, "sort") === "-email")).toBe(true);

    const menuButton = v.container.querySelector<HTMLButtonElement>("[aria-label='Options for the column Language']")!;
    await act(async () => menuButton.click());
    const filterItem = [...v.container.querySelectorAll<HTMLButtonElement>("[role=menuitem]")].find((b) => b.textContent === "Filter…")!;
    await act(async () => filterItem.click());
    const arabic = [...v.container.querySelectorAll<HTMLLabelElement>(".list-filter label")].find((l) => l.textContent === "Arabic")!;
    await act(async () => arabic.querySelector("input")!.click());
    await act(async () => v.container.querySelector<HTMLFormElement>(".list-filter form")!.requestSubmit());
    await settle();
    expect(calls.some((c) => param(c.url, "filter") === "language eq 'ar'")).toBe(true);
    expect(v.container.querySelector(".list-chips")?.textContent).toContain("Language is Arabic");
    expect(param(window.location.search, "filter")).toBe("language eq 'ar'");
  });

  it("offers the values a text column holds in its filter, and one click filters the list", async () => {
    const calls: { method: string; url: string; body: unknown }[] = [];
    serve(calls);
    view = await render(
      <I18nProvider initial="en">
        <ListView
          listKey="identity.users"
          titleKey="identity.users.title"
          countKey="identity.users.count"
          searchPlaceholderKey="identity.users.search"
          filterValues={{ email: async () => ["Government", "VIP"] }}
        />
      </I18nProvider>,
    );
    await settle();
    await settle();
    const menuButton = view.container.querySelector<HTMLButtonElement>("[aria-label='Options for the column E-mail']")!;
    await act(async () => menuButton.click());
    const filterItem = [...view.container.querySelectorAll<HTMLButtonElement>("[role=menuitem]")].find((b) => b.textContent === "Filter…")!;
    await act(async () => filterItem.click());
    await settle();
    const choices = [...view.container.querySelectorAll<HTMLButtonElement>(".list-filter [role=listbox] button")].map((b) => b.textContent);
    expect(choices).toEqual(["Government", "VIP"]);
    const input = view.container.querySelector<HTMLInputElement>(".list-filter input")!;
    await act(async () => {
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value")!.set!.call(input, "vi");
      input.dispatchEvent(new Event("input", { bubbles: true }));
    });
    expect([...view.container.querySelectorAll<HTMLButtonElement>(".list-filter [role=listbox] button")].map((b) => b.textContent)).toEqual(["VIP"]);
    await act(async () => view!.container.querySelector<HTMLButtonElement>(".list-filter [role=listbox] button")!.click());
    await settle();
    expect(calls.some((c) => param(c.url, "filter") === "email contains 'VIP'")).toBe(true);
    expect(view.container.querySelector(".list-filter")).toBeNull();
  });

  it("switches header filters on different columns between every and any", async () => {
    const calls: { method: string; url: string; body: unknown }[] = [];
    serve(calls);
    window.history.replaceState(null, "", "/identity/users?filter=" + encodeURIComponent("language eq 'ar' and displayName contains 'Person'"));
    const v = await show();
    const toggle = v.container.querySelector<HTMLButtonElement>(".list-match")!;
    expect(toggle.textContent).toBe("Match: every filter");
    expect(toggle.getAttribute("aria-pressed")).toBe("false");
    await act(async () => toggle.click());
    await settle();
    expect(toggle.getAttribute("aria-pressed")).toBe("true");
    expect(toggle.textContent).toBe("Match: any column's filter");
    const last = calls.filter((c) => c.url.startsWith("/api/identity/users?")).at(-1)!;
    expect(param(last.url, "filter")).toBe("language eq 'ar' or displayName contains 'Person'");
    expect(param(window.location.search, "filter")).toBe("language eq 'ar' or displayName contains 'Person'");
    // Both chips stay editable conditions, not one opaque view filter.
    expect(v.container.querySelectorAll(".list-chip").length).toBe(2);
  });

  it("groups with counts and drills into a group with Enter", async () => {
    const calls: { method: string; url: string; body: unknown }[] = [];
    serve(calls);
    const v = await show();
    const menuButton = v.container.querySelector<HTMLButtonElement>("[aria-label='Options for the column Language']")!;
    await act(async () => menuButton.click());
    const groupItem = [...v.container.querySelectorAll<HTMLButtonElement>("[role=menuitem]")].find((b) => b.textContent === "Group by this column")!;
    await act(async () => groupItem.click());
    await settle();
    expect(calls.some((c) => c.url.includes("groupBy=language"))).toBe(true);
    expect(v.container.textContent).toContain("10 rows");
    grid().focus();
    await key(grid(), "Enter");
    await settle();
    expect(calls.some((c) => param(c.url, "filter") === "language eq 'ar'" && !c.url.includes("groupBy"))).toBe(true);
  });

  it("applies a built-in view and saves the current state as a personal view", async () => {
    const calls: { method: string; url: string; body: unknown }[] = [];
    serve(calls);
    const v = await show();
    const viewsButton = [...v.container.querySelectorAll<HTMLButtonElement>("button")].find((b) => b.textContent?.startsWith("View:"))!;
    await act(async () => viewsButton.click());
    const preset = [...v.container.querySelectorAll<HTMLButtonElement>("[role=menuitemradio]")].find((b) => b.textContent === "Active users")!;
    await act(async () => preset.click());
    await settle();
    expect(calls.some((c) => param(c.url, "filter") === "language eq 'ar'")).toBe(true);

    await act(async () => viewsButton.click());
    const saveAs = [...v.container.querySelectorAll<HTMLButtonElement>("[role=menuitem]")].find((b) => b.textContent === "Save as a new view…")!;
    await act(async () => saveAs.click());
    const name = v.container.querySelector<HTMLInputElement>(".list-save input:not([type=checkbox])")!;
    setInput(name, "My Arabic users");
    await act(async () => v.container.querySelector<HTMLFormElement>(".list-save form")!.requestSubmit());
    await settle();
    const post = calls.find((c) => c.method === "POST")!;
    expect(post.url).toBe("/api/lists/identity.users/views");
    expect(post.body).toMatchObject({ name: "My Arabic users", filter: "language eq 'ar'", sort: "displayName", columns: ["displayName", "email", "language"] });
  });
});

describe("saved views and the share permission", () => {
  const saved = { listKey: "identity.users", isDefault: false, columns: ["displayName", "email", "language"], sort: null, filter: null, search: null, groupBy: null, updatedAt: "", version: 1 };
  const shared = { ...saved, id: "s1", name: "Team view", isShared: true, isMine: false };
  const mine = { ...saved, id: "p1", name: "My view", isShared: false, isMine: true };

  /** Picks a view, changes it (a sort from the header) and returns the actions the views menu offers. */
  async function actionsOn(v: Rendered, name: string) {
    const viewsButton = () => [...v.container.querySelectorAll<HTMLButtonElement>("button")].find((b) => b.textContent?.startsWith("View:"))!;
    await act(async () => viewsButton().click());
    const item = [...v.container.querySelectorAll<HTMLButtonElement>("[role=menuitemradio]")].find((b) => b.textContent?.startsWith(name))!;
    expect(item).toBeTruthy();
    await act(async () => item.click());
    await settle();
    const sortButton = [...v.container.querySelectorAll<HTMLButtonElement>(".list-sort")].find((b) => b.textContent?.startsWith("E-mail"))!;
    await act(async () => sortButton.click());
    await settle();
    await act(async () => viewsButton().click());
    expect(viewsButton().textContent).toContain(name);
    expect(viewsButton().textContent).toContain("modified");
    return [...v.container.querySelectorAll<HTMLButtonElement>("[role=menuitem]")].map((b) => b.textContent);
  }

  // Critic p05 round 12, plant P10: dropping the share check from the views menu offered a reader
  // without lists.views.share "Save changes" and "Delete" on the workspace's shared view, and every
  // unit test still passed.
  it("offers a reader who may not share no change to the workspace's shared view", async () => {
    serve([], { canShare: false, views: [shared, mine] });
    const actions = await actionsOn(await show(), "Team view");
    expect(actions).toContain("Save as a new view…");
    expect(actions).not.toContain("Save changes to this view");
    expect(actions).not.toContain("Delete this view");
  });

  it("offers a reader who may not share the changes to its own view", async () => {
    serve([], { canShare: false, views: [shared, mine] });
    const actions = await actionsOn(await show(), "My view");
    expect(actions).toContain("Save changes to this view");
    expect(actions).toContain("Delete this view");
  });

  it("offers a user who may share the changes to the workspace's shared view", async () => {
    serve([], { canShare: true, views: [shared, mine] });
    const actions = await actionsOn(await show(), "Team view");
    expect(actions).toContain("Save changes to this view");
    expect(actions).toContain("Delete this view");
  });

  it("offers no share box to a reader who may not share, and one to a user who may", async () => {
    for (const canShare of [false, true]) {
      serve([], { canShare, views: [shared, mine] });
      const v = await show();
      const viewsButton = [...v.container.querySelectorAll<HTMLButtonElement>("button")].find((b) => b.textContent?.startsWith("View:"))!;
      await act(async () => viewsButton.click());
      const saveAs = [...v.container.querySelectorAll<HTMLButtonElement>("[role=menuitem]")].find((b) => b.textContent === "Save as a new view…")!;
      await act(async () => saveAs.click());
      expect(v.container.querySelectorAll(".list-save input[type=checkbox]").length).toBe(canShare ? 2 : 1);
      v.unmount();
      view = undefined;
    }
  });
});

describe("a screen's record form beside the list", () => {
  afterEach(() => window.localStorage.clear());

  async function showForm(language: "en" | "ar") {
    window.history.replaceState(null, "", `/identity/users?open=${people[3]!.id}`);
    view = await render(
      <I18nProvider initial={language}>
        <ShortcutProvider>
          <ListView
            listKey="identity.users"
            titleKey="identity.users.title"
            countKey="identity.users.count"
            searchPlaceholderKey="identity.users.search"
            renderRecord={(id) => <div className="test-form">Form of {id}</div>}
          />
        </ShortcutProvider>
      </I18nProvider>,
    );
    await settle();
    await settle();
    return view;
  }

  const splitter = () => document.querySelector<HTMLElement>("[role=separator]")!;
  const share = () => Number(splitter().getAttribute("aria-valuenow"));
  const body = () => document.querySelector<HTMLElement>(".list-body")!;

  it("puts a keyboard splitter between the list and the form, which opens at the standard width", async () => {
    serve();
    const v = await showForm("en");
    expect(v.container.querySelector(".test-form")?.textContent).toContain(people[3]!.id);
    expect(splitter().getAttribute("aria-orientation")).toBe("vertical");
    expect(splitter().getAttribute("aria-controls")).toBe(v.container.querySelector(".list-record")!.id);
    expect(splitter().tabIndex).toBe(0);
    expect(splitter().getAttribute("aria-label")).toBe("Resize the record panel");
    expect(share()).toBe(48);
    expect(splitter().getAttribute("aria-valuetext")).toBe("48 percent of the list area");
    expect(body().style.getPropertyValue("--record-share")).toBe("48%");
  });

  it("widens and narrows from the keyboard and keeps the choice for the list", async () => {
    serve();
    await showForm("en");
    await key(splitter(), "ArrowLeft");
    expect(share()).toBe(52);
    await key(splitter(), "ArrowRight");
    await key(splitter(), "ArrowRight");
    expect(share()).toBe(44);
    await key(splitter(), "End");
    expect(share()).toBe(75);
    expect(body().style.getPropertyValue("--record-share")).toBe("75%");
    await key(splitter(), "Enter");
    expect(share()).toBe(48);
    await key(splitter(), "Home");
    expect(share()).toBe(30);
    expect(window.localStorage.getItem("erp.lists.recordShare.identity.users")).toBe("30");
    view?.unmount();
    view = undefined;
    await showForm("en");
    expect(share()).toBe(30);
  });

  it("widens with the arrow pointing away from the form in Arabic, and says the width in Arabic", async () => {
    serve();
    await showForm("ar");
    await key(splitter(), "ArrowRight");
    expect(share()).toBe(52);
    expect(splitter().getAttribute("aria-label")).toBe("تغيير عرض لوحة السجل");
    expect(splitter().getAttribute("aria-valuetext")).toContain("بالمئة من مساحة القائمة");
  });

  it("switches the form between standard and widest with Alt+W from anywhere on the screen", async () => {
    serve();
    await showForm("en");
    const altW = () =>
      act(async () => {
        (document.activeElement ?? document.body).dispatchEvent(new KeyboardEvent("keydown", { key: "w", code: "KeyW", altKey: true, bubbles: true, cancelable: true }));
      });
    await altW();
    expect(share()).toBe(75);
    await altW();
    expect(share()).toBe(48);
  });

  it("has no splitter when no record is open or the list shows its own details panel", async () => {
    serve();
    const v = await show();
    expect(v.container.querySelector("[role=separator]")).toBeNull();
    expect(body().style.getPropertyValue("--record-share")).toBe("");
  });
});

describe("printing a list", () => {
  it("offers PDF, CSV and Excel in both languages, the screen's language first, and opens with Alt+Shift+R", async () => {
    mockFetch((_method, url) => {
      const parsed = new URL(url, "http://localhost");
      if (parsed.pathname.endsWith("/definition")) return { status: 200, body: { ...definition, printable: true } };
      if (parsed.pathname.endsWith("/views")) return { status: 200, body: { items: [], total: 0 } };
      if (parsed.pathname === "/api/identity/users") return { status: 200, body: { items: people.slice(0, 5), total: 5, next: null, groups: null } };
      return { status: 404, body: {} };
    });
    view = await render(
      <I18nProvider initial="ar">
        <ShortcutProvider>
          <ListView listKey="identity.users" titleKey="identity.users.title" countKey="identity.users.count" searchPlaceholderKey="identity.users.search" />
        </ShortcutProvider>
      </I18nProvider>,
    );
    await settle();
    await settle();
    const button = view.container.querySelector<HTMLButtonElement>('button[aria-haspopup="menu"][aria-keyshortcuts]')!;
    expect(button.getAttribute("aria-keyshortcuts")).toBe("Alt+Shift+R");
    await act(async () => {
      document.activeElement!.dispatchEvent(new KeyboardEvent("keydown", { key: "R", code: "KeyR", altKey: true, shiftKey: true, bubbles: true, cancelable: true }));
    });
    await settle();
    const items = [...view.container.querySelectorAll<HTMLAnchorElement>('[role="menu"] [role="menuitem"]')];
    expect(items.map((a) => `${param(a.getAttribute("href")!, "format")}:${param(a.getAttribute("href")!, "language")}`)).toEqual([
      "pdf:ar", "pdf:en", "csv:ar", "csv:en", "xlsx:ar", "xlsx:en",
    ]);
    expect(items[2]!.textContent).toBe("CSV بالعربية");
    expect(document.activeElement).toBe(items[0]);
  });
});

describe("view tabs", () => {
  const tabs = () => [...document.querySelectorAll<HTMLElement>('.list-tabs [role="radio"]')];

  it("show the standard view and each built-in view as a tab, the standard one selected, one tab stop", async () => {
    serve();
    await show();
    expect(tabs().map((t) => t.querySelector(".list-tab-label")?.textContent)).toEqual(["Standard", "Active users"]);
    expect(tabs().map((t) => t.getAttribute("aria-checked"))).toEqual(["true", "false"]);
    expect(tabs().map((t) => t.tabIndex)).toEqual([0, -1]);
    expect(document.querySelector('.list-tabs')?.getAttribute("aria-label")).toBe("Views");
  });

  it("open a view on a click and on the arrow keys, narrowing the list by the view's filter", async () => {
    const calls: { method: string; url: string; body: unknown }[] = [];
    serve(calls);
    await show();
    await act(async () => tabs()[1]!.click());
    await settle();
    expect(tabs().map((t) => t.getAttribute("aria-checked"))).toEqual(["false", "true"]);
    const last = calls.filter((c) => c.url.startsWith("/api/identity/users?")).at(-1)!;
    expect(param(last.url, "filter")).toContain("language eq 'ar'");
    await key(tabs()[1]!.parentElement!, "ArrowLeft");
    await settle();
    expect(tabs().map((t) => t.getAttribute("aria-checked"))).toEqual(["true", "false"]);
  });

  it("show how many rows each view holds only when the screen asks for counts, one small request per view", async () => {
    const calls: { method: string; url: string; body: unknown }[] = [];
    serve(calls);
    view = await render(
      <I18nProvider initial="en">
        <ListView listKey="identity.users" titleKey="identity.users.title" countKey="identity.users.count" searchPlaceholderKey="identity.users.search" viewCounts />
      </I18nProvider>,
    );
    await settle();
    await settle();
    await wait(5);
    expect(tabs().map((t) => t.querySelector(".list-tab-count")?.textContent)).toEqual(["30", "30"]);
    const counting = calls.filter((c) => param(c.url, "take") === "1");
    expect(counting.map((c) => param(c.url, "filter"))).toEqual([null, "language eq 'ar'"]);
    // Without the flag no counting request is made.
    view.unmount();
    calls.length = 0;
    await show();
    expect(calls.filter((c) => param(c.url, "take") === "1")).toHaveLength(0);
  });
});

describe("the room a cut value asks for", () => {
  /** A cell of the given outer width, inline padding and border (jsdom lays nothing out: the box is given). */
  function cell(width: number, padding: number, border: number): HTMLElement {
    const td = document.createElement("td");
    td.style.paddingInlineStart = `${padding}px`;
    td.style.paddingInlineEnd = `${padding}px`;
    document.body.appendChild(td);
    Object.defineProperty(td, "clientWidth", { value: width - border });
    td.getBoundingClientRect = () => ({ width, height: 20, top: 0, left: 0, right: width, bottom: 20, x: 0, y: 0, toJSON: () => ({}) }) as DOMRect;
    return td;
  }
  afterEach(() => document.querySelectorAll("td").forEach((td) => td.remove()));

  it("asks for exactly what a short value lacks", () => {
    expect(valueRoom(cell(160, 8, 1), 40, 16)).toBe(201);
  });

  it("caps the TEXT at 40rem, with the cell's padding and border on top, so a value just under 40rem is shown whole", () => {
    // A 636px text (under 40rem = 640px) in a cell with 8px padding each side and a 1px border needs 653px.
    const td = cell(400, 8, 1);
    const room = valueRoom(td, 636 + 16 + 1 - 400, 16);
    expect(room).toBeGreaterThanOrEqual(636 + 16 + 1);
    // A longer value is cut at 40rem of text: the cell is never wider than that, padding and border included.
    expect(valueRoom(td, 2000, 16)).toBe(640 + 16 + 1 + 1);
  });
});
