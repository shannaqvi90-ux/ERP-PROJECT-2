import { act } from "react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { I18nProvider, translate } from "../../kernel/i18n";
import { SessionProvider } from "../../kernel/session";
import { ShortcutProvider } from "../../kernel/shortcuts";
import { mockFetch, render, settle, type Rendered } from "../../test/render";
import { ExportsPage } from "./ExportsPage";
import type { TenantExport } from "./types";

let view: Rendered | undefined;
beforeEach(() => localStorage.clear());
afterEach(() => {
  view?.unmount();
  view = undefined;
});

const exportRow = (over: Partial<TenantExport> = {}): TenantExport => ({
  id: "e1", status: "succeeded", format: "csv", jobId: null, fileCount: 7, byteSize: 3145728, recordCounts: { "contacts.contacts": 10 }, failure: null, failureCode: null,
  createdAt: "2026-11-18T09:00:00Z", finishedAt: "2026-11-18T09:01:00Z", expiresAt: "2026-11-25T09:01:00Z", downloadCount: 0, downloadedAt: null, downloadable: true, ...over,
});

const session = (permissions: string[]) => ({
  authenticated: true,
  user: { id: "u1", email: "admin@alnoor.example", displayName: "Mariam", language: "en" },
  tenant: { id: "t1", code: "alnoor", nameEn: "Al Noor Trading LLC", nameAr: "شركة النور" },
  permissions, menu: [], expiresAt: null,
});

async function open(permissions: string[], items: TenantExport[], language: "en" | "ar" = "en") {
  localStorage.setItem("erp.language", language);
  const calls = mockFetch((method, url) => {
    if (url === "/api/auth/session") return { status: 200, body: { ...session(permissions), user: { ...session(permissions).user, language } } };
    if (method === "GET" && url === "/api/jobs/jobs/j1")
      return { status: 200, body: { id: "j1", status: "running", progress: 64, progressEn: "Writing attachments: 9 of 14 (180 of 280 MB).", progressAr: "كتابة المرفقات: 9 من 14 (180 من 280 ميغابايت)." } };
    if (method === "GET" && url === "/api/importexport/tenant-exports") return { status: 200, body: { items } };
    if (method === "POST" && url === "/api/importexport/tenant-exports") return { status: 202, body: exportRow({ status: "queued" }) };
    return { status: 404, body: {} };
  });
  view = await render(
    <I18nProvider>
      <SessionProvider>
        <ShortcutProvider>
          <ExportsPage />
        </ShortcutProvider>
      </SessionProvider>
    </I18nProvider>,
  );
  await settle();
  await settle();
  return calls;
}

describe("ExportsPage", () => {
  it("lists the exports with their contents and a download for a ready one", async () => {
    await open(["importexport.exports.read", "importexport.exports.create", "importexport.exports.download"], [exportRow(), exportRow({ id: "e2", status: "expired", downloadable: false })]);
    const rows = document.querySelectorAll('[data-testid="exports-table"] tbody tr');
    expect(rows).toHaveLength(2);
    expect(rows[0]!.textContent).toContain("Ready");
    expect(rows[0]!.textContent).toContain("7 files");
    expect(rows[0]!.querySelector('[data-testid="export-download"]')).not.toBeNull();
    expect(rows[1]!.textContent).toContain("Expired");
    expect(rows[1]!.querySelector('[data-testid="export-download"]')).toBeNull();
  });

  it("starts an export with the chosen format", async () => {
    const calls = await open(["importexport.exports.read", "importexport.exports.create"], []);
    expect(document.body.textContent).toContain("No export has been made yet.");
    const select = document.querySelector("select") as HTMLSelectElement;
    await act(async () => {
      select.value = "json";
      select.dispatchEvent(new Event("change", { bubbles: true }));
    });
    await act(async () => {
      (document.querySelector('[data-testid="export-start"]') as HTMLButtonElement).click();
      await new Promise((resolve) => setTimeout(resolve, 0));
    });
    expect(calls.find((c) => c.method === "POST")?.body).toEqual({ format: "json" });
  });

  it("offers no start to someone who may only read, and no start while one is running", async () => {
    await open(["importexport.exports.read"], [exportRow({ status: "running", downloadable: false })]);
    expect(document.querySelector('[data-testid="export-start"]')).toBeNull();
    view?.unmount();
    await open(["importexport.exports.read", "importexport.exports.create"], [exportRow({ status: "running", downloadable: false })]);
    expect((document.querySelector('[data-testid="export-start"]') as HTMLButtonElement).disabled).toBe(true);
  });

  it("shows why a failed export failed and lets the administrator try again with the same format, so a failure never blocks the next export", async () => {
    const calls = await open(["importexport.exports.read", "importexport.exports.create"], [exportRow({ id: "e3", status: "failed", format: "json", downloadable: false, failure: "The export could not read or write the files it needs.", failureCode: "exportStorage" })]);
    expect(document.querySelector('[data-testid="exports-table"] tbody tr')!.textContent).toContain("The export could not read or write the files it needs.");
    expect((document.querySelector('[data-testid="export-start"]') as HTMLButtonElement).disabled).toBe(false);
    await act(async () => {
      (document.querySelector('[data-testid="export-retry"]') as HTMLButtonElement).click();
      await new Promise((resolve) => setTimeout(resolve, 0));
    });
    expect(calls.find((c) => c.method === "POST")?.body).toEqual({ format: "json" });
  });

  it("shows how far an export being written has got, from its background job, in the reader's language", async () => {
    const running = exportRow({ status: "queued", jobId: "j1", downloadable: false });
    const calls = await open(["importexport.exports.read", "importexport.exports.create", "jobs.jobs.read"], [running]);
    expect(calls.some((c) => c.url === "/api/jobs/jobs/j1")).toBe(true);
    const row = document.querySelector('[data-testid="exports-table"] tbody tr')!;
    expect(row.textContent).toContain("Being written");
    const progress = row.querySelector('[data-testid="export-progress"]')!;
    expect((progress.querySelector("progress") as HTMLProgressElement).value).toBe(64);
    expect(progress.textContent).toContain("64% written");
    expect(progress.textContent).toContain("Writing attachments: 9 of 14 (180 of 280 MB).");
    view?.unmount();
    await open(["importexport.exports.read", "importexport.exports.create", "jobs.jobs.read"], [running], "ar");
    const arabic = document.querySelector('[data-testid="export-progress"]')!;
    expect(arabic.textContent).toContain("كتابة المرفقات");
    expect(arabic.textContent).not.toContain("Writing");
  });

  it("asks nothing of the jobs when the reader may not see them, and still says the export's state", async () => {
    const calls = await open(["importexport.exports.read"], [exportRow({ status: "queued", jobId: "j1", downloadable: false })]);
    expect(calls.some((c) => c.url.startsWith("/api/jobs/"))).toBe(false);
    expect(document.querySelector('[data-testid="exports-table"] tbody tr')!.textContent).toContain("Waiting");
    expect(document.querySelector('[data-testid="export-progress"]')).toBeNull();
  });

  it("says counts with the right Arabic form for none, one, two, a few and many", () => {
    const holds = (count: number) => translate("ar", "importexport.exports.holds", { count, size: "1", kind: "CSV" });
    expect([0, 1, 2, 7, 12].map(holds).map((text) => text.split("،")[0])).toEqual(["لا ملفات", "ملف واحد", "ملفان", "7 ملفات", "12 ملفًا"]);
    const valid = (count: number) => translate("ar", "importexport.import.validRows", { count });
    expect([1, 2, 3].map(valid)).toEqual(["صف واحد صالح", "صفان صالحان", "3 صفوف صالحة"]);
    const checked = translate("ar", "importexport.import.checked", { valid: valid(2), failed: translate("ar", "importexport.import.failedRows", { count: 2 }) });
    expect(checked).toContain("صفان صالحان وصفان بهما مشكلات");
  });
});
