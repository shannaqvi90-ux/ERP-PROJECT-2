import { defineConfig, devices } from "@playwright/test";

// The stack under test is started by ./erp verify (compose) and passed in as ERP_BASE_URL.
const workers = Number.parseInt(process.env.ERP_E2E_WORKERS ?? "1", 10);
if (!Number.isInteger(workers) || workers < 1 || workers > 8) throw new Error(`ERP_E2E_WORKERS=${process.env.ERP_E2E_WORKERS} must be a whole number from 1 to 8`);

// client-isolation.spec.ts (p04's) signs in as the first set's administrators of both workspaces by
// their addresses and changes their preferences: it runs after every other spec, alone.
const alone = ["client-isolation.spec.ts"];

export default defineConfig({
  testDir: "./specs",
  timeout: 30_000,
  expect: { timeout: 10_000 },
  // Files are shared out between ERP_E2E_WORKERS workers (./erp verify: 2, owner decision #80); the
  // tests of one file run in order in one worker. Each worker signs in as its own named demo people
  // (specs/demo.ts, person), seeded once per worker on the verify stack (Erp:Seed:WorkerUsers).
  fullyParallel: false,
  workers: workers,
  retries: 0,
  reporter: [["list"], ["json", { outputFile: process.env.ERP_E2E_REPORT ?? "test-results/report.json" }]],
  use: {
    baseURL: process.env.ERP_BASE_URL ?? "http://localhost:8080",
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
    locale: "en-US",
    ...(process.env.ERP_CHROMIUM ? { launchOptions: { executablePath: process.env.ERP_CHROMIUM } } : {}),
  },
  projects: [
    // "teardown": the alone project starts once every other spec has finished, whether or not one failed.
    { name: "chromium", use: { ...devices["Desktop Chrome"] }, testIgnore: alone, teardown: "chromium-alone" },
    { name: "chromium-alone", use: { ...devices["Desktop Chrome"] }, testMatch: alone },
  ],
});
