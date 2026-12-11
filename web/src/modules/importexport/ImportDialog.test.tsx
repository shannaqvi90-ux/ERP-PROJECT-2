import { act } from "react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { I18nProvider } from "../../kernel/i18n";
import { ShortcutProvider } from "../../kernel/shortcuts";
import { render, settle, type Rendered } from "../../test/render";
import { ImportDialog } from "./ImportDialog";
import type { ImportSession } from "./types";

let view: Rendered | undefined;
beforeEach(() => localStorage.clear());
afterEach(() => {
  view?.unmount();
  view = undefined;
});

const fields = {
  items: [
    { key: "name", label: "Name", labelEn: "Name", labelAr: "الاسم", required: false, custom: false, example: null },
    { key: "email", label: "E-mail", labelEn: "E-mail", labelAr: "البريد الإلكتروني", required: false, custom: false, example: null },
    { key: "custom.cfRegion", label: "Region", labelEn: "Region", labelAr: "المنطقة", required: false, custom: true, example: null },
  ],
  oneOfRequired: ["name"], formats: ["csv", "xlsx"], maxFileBytes: 26214400, maxRows: 50000, maxColumns: 80, listPath: "/api/contacts/contacts", canUpdate: false,
};

const session = (over: Partial<ImportSession> = {}): ImportSession => ({
  id: "s1", recordType: "contacts.contacts", fileName: "contacts.csv", format: "csv", status: "uploaded", rowCount: 2,
  columns: [
    { index: 0, header: "Name", field: "name", source: "name", sample: ["Al Noor", "Sara"] },
    { index: 1, header: "Mail", field: null, source: null, sample: ["a@x.ae"] },
  ],
  rows: [["Al Noor", "a@x.ae"]], onError: "reject", dryRun: false, rowsChecked: 0, rowsValid: 0, rowsImported: 0, rowsFailed: 0, rowsDuplicate: 0, rowsUpdated: 0, onDuplicate: "create", jobId: null, issues: [], failure: null,
  failureCode: null, hasErrorFile: false, missingFields: [], createdAt: "2026-11-18T09:00:00Z", finishedAt: null, version: 1, ...over,
});

type Call = { method: string; url: string; body: unknown };

/** A server that answers the import endpoints; `after` says what each next step answers. */
function serve(steps: { upload?: () => { status: number; body: unknown }; run?: () => { status: number; body: unknown }; poll?: () => ImportSession } = {}) {
  const calls: Call[] = [];
  globalThis.fetch = (async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input);
    const method = init?.method ?? "GET";
    const raw = init?.body;
    calls.push({ method, url, body: raw instanceof File ? { file: raw.name } : raw ? JSON.parse(String(raw)) : undefined });
    const reply = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
    if (url.endsWith("/fields")) return reply(200, fields);
    if (method === "POST" && url.endsWith("/imports")) {
      const r = steps.upload?.() ?? { status: 201, body: session() };
      return reply(r.status, r.body);
    }
    if (method === "PUT" && url.endsWith("/mapping")) return reply(200, session({ version: 2, columns: [session().columns[0]!, { index: 1, header: "Mail", field: "email", source: "you", sample: ["a@x.ae"] }] }));
    if (method === "POST" && url.endsWith("/run")) {
      const r = steps.run?.() ?? { status: 200, body: session({ status: "completed", rowsImported: 2, rowsValid: 2, rowsChecked: 2 }) };
      return reply(r.status, r.body);
    }
    if (method === "GET" && url.includes("/imports/s1")) return reply(200, steps.poll?.() ?? session({ status: "completed", rowsImported: 2 }));
    return reply(404, {});
  }) as typeof fetch;
  return calls;
}

async function open(onDone: () => void = () => undefined) {
  view = await render(
    <I18nProvider>
      <ShortcutProvider>
        <ImportDialog table="contacts.contacts" titleKey="importexport.kind.contacts" onClose={() => undefined} onDone={onDone} />
      </ShortcutProvider>
    </I18nProvider>,
  );
  await settle();
}

async function choose(name = "contacts.csv") {
  const input = document.querySelector<HTMLInputElement>('[data-testid="import-file"]')!;
  const file = new File(["Name,Mail\nAl Noor,a@x.ae\n"], name, { type: "text/csv" });
  Object.defineProperty(input, "files", { value: [file], configurable: true });
  await act(async () => {
    input.dispatchEvent(new Event("change", { bubbles: true }));
    await new Promise((resolve) => setTimeout(resolve, 0));
  });
}

const button = (text: RegExp) => [...document.querySelectorAll<HTMLButtonElement>("button")].find((b) => text.test(b.textContent ?? ""))!;

describe("ImportDialog", () => {
  it("shows the file chooser first, with the limits and the template", async () => {
    serve();
    await open();
    expect(document.querySelector('[data-testid="import-file"]')).not.toBeNull();
    expect(document.body.textContent).toContain("Import contacts");
    expect(document.body.textContent).toContain("50,000");
    expect(document.querySelector<HTMLAnchorElement>("a[download]")?.getAttribute("href")).toBe("/api/importexport/contacts.contacts/template");
  });

  it("sends the chosen file by its bytes with its name, then shows the columns with the fields they fill", async () => {
    const calls = serve();
    await open();
    await choose();
    const upload = calls.find((c) => c.method === "POST");
    expect(upload?.url).toBe("/api/importexport/contacts.contacts/imports");
    expect(upload?.body).toEqual({ file: "contacts.csv" });
    const rows = document.querySelectorAll('[data-testid="import-mapping"] tbody tr');
    expect(rows).toHaveLength(2);
    expect((rows[0]!.querySelector("select") as HTMLSelectElement).value).toBe("name");
    expect((rows[1]!.querySelector("select") as HTMLSelectElement).value).toBe("");
    expect(document.body.textContent).toContain("Region");
  });

  it("changes the field of a column through the mapping endpoint and imports", async () => {
    const calls = serve();
    let done = 0;
    await open(() => done++);
    await choose();
    const select = document.querySelectorAll('[data-testid="import-mapping"] tbody tr')[1]!.querySelector("select") as HTMLSelectElement;
    await act(async () => {
      select.value = "email";
      select.dispatchEvent(new Event("change", { bubbles: true }));
      await new Promise((resolve) => setTimeout(resolve, 0));
    });
    expect(calls.find((c) => c.method === "PUT")?.body).toEqual({ columns: [{ index: 1, field: "email" }] });
    await act(async () => {
      button(/Import 2 rows/).click();
      await new Promise((resolve) => setTimeout(resolve, 0));
    });
    expect(calls.find((c) => c.url.endsWith("/run"))?.body).toEqual({ dryRun: false, onError: "reject", onDuplicate: "create" });
    expect(document.querySelector('[data-testid="import-done"]')?.textContent).toContain("Imported 2 rows");
    await act(async () => button(/Close/).click());
    expect(done).toBe(1);
  });

  it.each([[false, ["create", "skip"]], [true, ["create", "skip", "update"]]])("offers the update choice only to a user who may also change contacts (canUpdate %s)", async (canUpdate, expected) => {
    fields.canUpdate = canUpdate;
    try {
      serve();
      await open();
      await choose();
      const options = [...document.querySelectorAll('[data-testid="import-on-duplicate"] option')].map((o) => (o as HTMLOptionElement).value);
      expect(options).toEqual(expected);
    } finally {
      fields.canUpdate = false;
    }
  });

  it("asks for a check without writing and shows the problems with their rows", async () => {
    const calls = serve({
      run: () => ({
        status: 200,
        body: session({ status: "checked", dryRun: true, rowsChecked: 2, rowsValid: 1, rowsFailed: 1, hasErrorFile: true, issues: [{ row: 3, field: "email", fieldLabel: "E-mail", code: "email", message: "Enter a valid e-mail." }] }),
      }),
    });
    await open();
    await choose();
    await act(async () => {
      button(/Check only/).click();
      await new Promise((resolve) => setTimeout(resolve, 0));
    });
    expect(calls.find((c) => c.url.endsWith("/run"))?.body).toMatchObject({ dryRun: true });
    expect(document.querySelector('[data-testid="import-checked"]')?.textContent).toContain("1 row has problems");
    expect(document.querySelector('[data-testid="import-issues"]')?.textContent).toContain("Enter a valid e-mail.");
    expect(document.querySelector<HTMLAnchorElement>('[data-testid="import-errors"]')?.getAttribute("href")).toBe("/api/importexport/contacts.contacts/imports/s1/errors");
  });

  it.each([
    ["en", "1 row has problems", "Correct these rows"],
    ["ar", "صف واحد به مشكلات", "صحّح هذه الصفوف"],
  ] as const)("puts the result of a check first, folds the mapping under it, announces it and gives it the focus when rows have problems (%s)", async (language, failedText, nextText) => {
    localStorage.setItem("erp.language", language);
    serve({
      run: () => ({
        status: 200,
        body: session({ status: "checked", dryRun: true, rowsChecked: 2, rowsValid: 1, rowsFailed: 1, hasErrorFile: true, issues: [{ row: 3, field: "email", fieldLabel: "E-mail", code: "email", message: "Enter a valid e-mail." }] }),
      }),
    });
    await open();
    await choose();
    expect((document.querySelector('[data-testid="import-mapping"]')!.closest("details") as HTMLDetailsElement).open).toBe(true);
    await act(async () => {
      (document.querySelector('[data-testid="import-check"]') as HTMLButtonElement).click();
      await new Promise((resolve) => setTimeout(resolve, 10));
    });
    // The focus moves once the result is on the screen.
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 10));
    });
    const report = document.querySelector<HTMLElement>('[data-testid="import-report"]')!;
    const mapping = document.querySelector('[data-testid="import-mapping"]')!;
    // The result comes before the mapping, and the mapping is folded so the result, its problems and the error file are in view.
    expect(report.compareDocumentPosition(mapping) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect((mapping.closest("details") as HTMLDetailsElement).open).toBe(false);
    for (const id of ["import-checked", "import-errors", "import-issues"]) expect(report.querySelector(`[data-testid="${id}"]`)).not.toBeNull();
    expect(document.activeElement).toBe(report);
    expect(report.getAttribute("aria-labelledby")).toBeTruthy();
    const announce = document.querySelector('[data-testid="import-announce"]')!;
    expect(announce.getAttribute("aria-live")).toBe("polite");
    expect(announce.textContent).toContain(failedText);
    expect(announce.textContent).toContain(nextText);
    // Enter on the result imports nothing; the error file is the next stop of the keyboard.
    const focusables = [...report.querySelectorAll<HTMLElement>("a[href], button, [tabindex='0']")];
    expect(focusables[0]?.getAttribute("data-testid")).toBe("import-errors");
    localStorage.removeItem("erp.language");
  });

  it("a check that finds nothing wrong says so at the top and leaves the focus on Import", async () => {
    serve({ run: () => ({ status: 200, body: session({ status: "checked", dryRun: true, rowsChecked: 2, rowsValid: 2, rowsFailed: 0 }) }) });
    await open();
    await choose();
    await act(async () => {
      (document.querySelector('[data-testid="import-check"]') as HTMLButtonElement).click();
      await new Promise((resolve) => setTimeout(resolve, 10));
    });
    // The focus moves once the result is on the screen.
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 10));
    });
    expect(document.querySelector('[data-testid="import-checked"]')?.textContent).toContain("Every row can be imported.");
    expect(document.activeElement).toBe(document.querySelector('[data-testid="import-run"]'));
    expect(document.querySelector('[data-testid="import-announce"]')?.textContent).toContain("2 rows are valid");
  });

  it("an import refused for its rows shows the reason and the problems first and gives them the focus", async () => {
    serve({
      run: () => ({
        status: 200,
        body: session({ status: "failed", rowsChecked: 2, rowsValid: 1, rowsFailed: 1, hasErrorFile: true, failure: "Nothing was imported: 1 row has problems.", failureCode: "importRowsRejected", issues: [{ row: 3, field: "email", fieldLabel: "E-mail", code: "email", message: "Enter a valid e-mail." }] }),
      }),
    });
    await open();
    await choose();
    await act(async () => {
      button(/Import 2 rows/).click();
      await new Promise((resolve) => setTimeout(resolve, 10));
    });
    // The focus moves once the result is on the screen.
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 10));
    });
    const report = document.querySelector<HTMLElement>('[data-testid="import-report"]')!;
    expect(report.querySelector('[data-testid="import-failed"]')?.textContent).toContain("Nothing was imported");
    expect(document.activeElement).toBe(report);
    expect((document.querySelector('[data-testid="import-mapping"]')!.closest("details") as HTMLDetailsElement).open).toBe(false);
  });

  it("cannot run a file until the required fields are mapped", async () => {
    serve({ upload: () => ({ status: 201, body: session({ missingFields: ["Name"], columns: [{ index: 0, header: "Mail", field: null, source: null, sample: [] }] }) }) });
    await open();
    await choose();
    expect(document.querySelector('[data-testid="import-missing"]')?.textContent).toContain("Name");
    expect(button(/Import 2 rows/).disabled).toBe(true);
    expect(button(/Check only/).disabled).toBe(true);
  });

  it("shows the server's reason when the file is refused", async () => {
    serve({ upload: () => ({ status: 400, body: { title: "Some fields need attention.", code: "validation", errors: { file: [{ code: "importEmpty", message: "The file is empty." }] } } }) });
    await open();
    await choose("empty.csv");
    expect(document.querySelector('[data-testid="import-problem"]')?.textContent).toBe("The file is empty.");
    expect(document.querySelector('[data-testid="import-file"]')).not.toBeNull();
  });

  it("looks at a file that runs in the background until it ends", async () => {
    serve({ run: () => ({ status: 202, body: session({ status: "running", rowCount: 6000 }) }) });
    await open();
    await choose();
    await act(async () => {
      button(/Import 2 rows|Import 6,000 rows/).click();
      await new Promise((resolve) => setTimeout(resolve, 0));
    });
    expect(document.querySelector('[data-testid="import-running"]')).not.toBeNull();
    await act(async () => {
      await new Promise((resolve) => setTimeout(resolve, 1400));
    });
    expect(document.querySelector('[data-testid="import-done"]')).not.toBeNull();
  });
});
