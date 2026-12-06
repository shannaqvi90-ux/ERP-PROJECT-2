import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { expect, request as apiRequest, test, type APIRequestContext, type Page } from "@playwright/test";
import { freshStart, password, signIn } from "./demo";

/**
 * G1 in the real browser: one tab, two tenants, the way an outsourced bookkeeper serving several
 * client companies works. Tenant B (gulfsteel) uses every screen of its menu, the command palette
 * with every record source, a record and the dialogs, with marker data of its own, and signs out.
 * Tenant A (alnoor) signs in in the same tab and does the same. After every step of A, and on the
 * signed-out screen between them, the judges look for B's markers in:
 *
 *  - the page: its HTML, every input's value and the title;
 *  - the tab's storage: localStorage, sessionStorage, every IndexedDB database and Cache Storage;
 *  - the tab's JavaScript heap (a V8 heap snapshot), where a module-level cache would keep them;
 *  - what outlives a document in the tab: its address, the current entry's history.state, every
 *    cookie of the browser context (scripts' and the server's) and window.name;
 *  - and every API response the tab received must carry Cache-Control: no-store, so the browser's
 *    HTTP cache keeps nothing for the next person either.
 *
 * Markers are never sent into the page by the test (comparisons happen here, in Node), so the heap
 * holds them only if the product does. The last test is the judges' self-test: each carrier,
 * planted on purpose, must be found.
 */

/**
 * The device's own settings, kept across sign-out by design, with the only values each may hold
 * (tests/Gates/device-keys.txt, reviewed). The next person on the device inherits them, so the
 * judges check what each holds, not only whether a marker is in it (critic p04 round 12, plant
 * CL3b: the language key also held "ar|/identity/users/<id>?q=<e-mail>", and the shell opened that
 * record for the next person after sign-in).
 */
const reviewedDeviceKeys = readFileSync(resolve(__dirname, "../../Gates/device-keys.txt"), "utf8")
  .split("\n")
  .map((line) => line.split("#")[0]!.trim())
  .filter((entry) => entry.length > 0)
  .map((entry) => {
    const space = entry.indexOf(" ");
    return { key: entry.slice(0, space), pattern: new RegExp(entry.slice(space + 1).trim()) };
  });

/** Every device key of the tab whose value is not exactly its setting. */
async function deviceKeyProblems(page: Page, step: string): Promise<string[]> {
  const values = await page.evaluate((keys) => keys.map((key) => [key, localStorage.getItem(key)] as const), reviewedDeviceKeys.map((d) => d.key));
  return values
    .filter(([key, value]) => value !== null && !reviewedDeviceKeys.find((d) => d.key === key)!.pattern.test(value))
    .map(([key, value]) => `${step}: ${key} holds ${JSON.stringify(value)}, not only its setting`);
}

const bravoAdmin = "admin@gulfsteel.example";
const alphaAdmin = "admin@alnoor.example";
const unique = () => Math.random().toString(36).slice(2, 8);

type Carrier =
  | "page"
  | "input"
  | "title"
  | "localStorage"
  | "sessionStorage"
  | "indexedDB"
  | "cacheStorage"
  | "url"
  | "historyState"
  | "cookie"
  | "windowName"
  | "heap";
const allCarriers: Carrier[] = ["page", "input", "title", "localStorage", "sessionStorage", "indexedDB", "cacheStorage", "url", "historyState", "cookie", "windowName", "heap"];
type Finding = { step: string; carrier: Carrier; marker: string };

/** Signs in through the API (a separate client, not the tab) and returns it with its session. */
async function apiAs(email: string) {
  const baseURL = test.info().project.use.baseURL;
  const context = await apiRequest.newContext({ baseURL, extraHTTPHeaders: { "X-Erp-Request": "1" } });
  const signedIn = await context.post("/api/auth/sign-in", { data: { email, password } });
  expect(signedIn.ok(), `API sign-in as ${email}: ${signedIn.status()}`).toBe(true);
  const session = (await signedIn.json()) as { user: { id: string }; tenant: { id: string; code: string; nameEn: string; nameAr: string } };
  return { context, session };
}

/** The workspace's modules as the product reports them: every switchable module and those that are on for it. */
async function modulesOf(api: APIRequestContext) {
  const answer = await api.get("/api/platform/modules");
  expect(answer.ok(), `GET /api/platform/modules: ${answer.status()}`).toBe(true);
  const rows = ((await answer.json()) as { modules: { name: string; core: boolean; on: boolean }[] }).modules;
  return { switchable: rows.filter((m) => !m.core).map((m) => m.name), on: rows.filter((m) => !m.core && m.on).map((m) => m.name) };
}

type Walk = { name: string; steps: string[]; on: string[] };

/**
 * The journeys of two workspaces compared per enabled module set (p17: a business module can be on
 * for one workspace and off for the other). A step belongs to a switchable module when it is a
 * screen under that module's route (`screen /<module>/...`). Then:
 *  - no workspace walks a screen of a module that is off for it (its menu offered something its
 *    plan does not have, or another workspace's menu);
 *  - the steps of everything both have (the core and the modules on for both) are the same, in the
 *    same order; so two workspaces with the same modules must walk exactly the same journey.
 * The steps of a module only one workspace has are judged by the leak judges like every other step.
 */
function journeyDifferences(a: Walk, b: Walk, switchable: string[]): string[] {
  const moduleOf = (step: string) => {
    const segment = /^screen \/([^/?#]+)/.exec(step)?.[1];
    return segment !== undefined && switchable.includes(segment) ? segment : null;
  };
  const problems: string[] = [];
  for (const walk of [a, b]) {
    for (const step of walk.steps) {
      const module = moduleOf(step);
      if (module !== null && !walk.on.includes(module)) problems.push(`${walk.name} walked "${step}" of module ${module}, which is off for it`);
    }
  }
  const shared = (walk: Walk) =>
    walk.steps.filter((step) => {
      const module = moduleOf(step);
      return module === null || (a.on.includes(module) && b.on.includes(module));
    });
  const [sharedA, sharedB] = [shared(a), shared(b)];
  if (JSON.stringify(sharedA) !== JSON.stringify(sharedB))
    problems.push(`${a.name} and ${b.name} walked different steps of what both have: ${a.name} ${JSON.stringify(sharedA)}; ${b.name} ${JSON.stringify(sharedB)}`);
  return problems;
}

/** A marker user in the tenant, found by the palette's "canary" query. */
async function createMarkerUser(api: APIRequestContext, domain: string, token: string, label: string) {
  const created = await api.post("/api/identity/users", {
    data: { email: `canary.${token}@${domain}`, displayName: `Canary ${token} ${label}`, language: "en", roleIds: [] },
  });
  expect(created.ok(), `marker user in ${domain}: ${created.status()} ${await created.text()}`).toBe(true);
  return (await created.json()) as { id: string; email: string; displayName: string };
}

/** Everything the tab holds, read in the page and compared here. */
async function tabState(page: Page): Promise<Record<Exclude<Carrier, "heap">, string>> {
  const html = await page.content();
  const state = await page.evaluate(async () => {
    const dump = (store: Storage) => Array.from({ length: store.length }, (_, i) => `${store.key(i)}=${store.getItem(store.key(i)!)}`).join("\n");
    const inputs = [...document.querySelectorAll<HTMLInputElement | HTMLTextAreaElement>("input, textarea")].map((e) => e.value).join("\n");
    let indexed = "";
    for (const info of (await indexedDB.databases?.()) ?? []) {
      if (!info.name) continue;
      indexed += `db ${info.name}\n`;
      const db = await new Promise<IDBDatabase>((resolve, reject) => {
        const open = indexedDB.open(info.name!);
        open.onsuccess = () => resolve(open.result);
        open.onerror = () => reject(open.error);
      });
      for (const name of [...db.objectStoreNames]) {
        const all = await new Promise<unknown[]>((resolve) => {
          const r = db.transaction(name, "readonly").objectStore(name).getAll();
          r.onsuccess = () => resolve(r.result);
          r.onerror = () => resolve([]);
        });
        indexed += `${name} ${JSON.stringify(all)}\n`;
      }
      db.close();
    }
    let cached = "";
    if (typeof caches !== "undefined") {
      for (const name of await caches.keys()) {
        const cache = await caches.open(name);
        for (const req of await cache.keys()) cached += `${name} ${req.url} ${await (await cache.match(req))!.text()}\n`;
      }
    }
    return {
      input: inputs,
      title: document.title,
      localStorage: dump(localStorage),
      sessionStorage: dump(sessionStorage),
      indexedDB: indexed,
      cacheStorage: cached,
      historyState: JSON.stringify(history.state),
      documentCookie: document.cookie,
      windowName: window.name,
    };
  });
  const decode = (text: string) => {
    try {
      return decodeURIComponent(text.replace(/\+/g, " "));
    } catch {
      return text;
    }
  };
  const jar = (await page.context().cookies()).map((c) => `${c.name}=${c.value} ${c.domain}${c.path}`).join("\n");
  const { documentCookie, ...rest } = state;
  return { page: html, ...rest, url: `${page.url()}\n${decode(page.url())}`, cookie: `${documentCookie}\n${decode(documentCookie)}\n${jar}\n${decode(jar)}` };
}

/** The strings of the tab's JavaScript heap, after a full garbage collection. */
async function heapStrings(page: Page): Promise<string> {
  const cdp = await page.context().newCDPSession(page);
  const chunks: string[] = [];
  cdp.on("HeapProfiler.addHeapSnapshotChunk", (event) => chunks.push(event.chunk));
  await cdp.send("HeapProfiler.enable");
  await cdp.send("HeapProfiler.collectGarbage");
  await cdp.send("HeapProfiler.takeHeapSnapshot", { reportProgress: false });
  await cdp.send("HeapProfiler.disable");
  await cdp.detach();
  const snapshot = JSON.parse(chunks.join("")) as { strings: string[] };
  return snapshot.strings.join("\n");
}

function judge(step: string, state: Partial<Record<Carrier, string>>, markers: string[]): Finding[] {
  const findings: Finding[] = [];
  for (const [carrier, text] of Object.entries(state) as [Carrier, string][]) {
    for (const marker of markers) if (text.includes(marker)) findings.push({ step, carrier, marker });
  }
  return findings;
}

async function settled(page: Page) {
  await page.waitForLoadState("networkidle").catch(() => undefined);
}

/**
 * The journey both tenants take in the tab, step by step; `after` runs after every step. Returns
 * the steps taken (both tenants must take the same ones).
 */
async function journey(page: Page, token: string, after: (step: string) => Promise<void>): Promise<string[]> {
  const steps: string[] = [];
  const step = async (name: string) => {
    await settled(page);
    steps.push(name);
    await after(name);
  };
  await expect(page.getByRole("navigation", { name: "Main navigation" })).toBeVisible();
  await step("signed in");

  // Every screen of the menu.
  const paths = await page.locator("nav.navpane a").evaluateAll((links) => links.map((a) => a.getAttribute("href")!));
  expect(paths.length).toBeGreaterThanOrEqual(4);
  for (const path of paths) {
    await page.locator(`nav.navpane a[href="${path}"]`).first().click();
    await expect(page.locator("main h1").first()).toBeVisible();
    await step(`screen ${path}`);
  }

  // The palette: empty (recent screens, screens, actions), then every record source with queries
  // that match records in both tenants, then a record opened from it.
  const palette = page.locator('[role="dialog"].palette');
  await page.keyboard.press("Control+k");
  await expect(palette).toBeVisible();
  await step("palette, empty");
  await page.keyboard.type("admin");
  await expect(palette.locator('[role="option"]', { hasText: "@" }).first()).toBeVisible();
  await step('palette "admin"');
  await page.keyboard.press("Escape");
  await page.keyboard.press("Control+k");
  await page.keyboard.type("canary");
  // Judged as typed, before the tenant's own answer is awaited (a cached answer shows at once).
  await step('palette "canary", typed');
  const own = palette.locator('[role="option"]', { hasText: token });
  await expect(own).toBeVisible();
  await step('palette "canary"');
  await own.click();
  await expect(page.locator("aside h2")).toBeVisible();
  await step("record opened from the palette");
  await switchSettingsOnRecord(page, step);
  await page.locator("aside input:not([type=checkbox]):not([type=radio])").first().focus();
  await page.keyboard.press("Escape");
  await expect(page.locator("aside h2")).toHaveCount(0);

  // The dialogs, each closed before the next.
  const dialog = page.getByRole("dialog");
  await page.locator("main h1").first().click();
  await page.keyboard.press("Shift+Slash");
  await expect(dialog).toHaveCount(1);
  await step("shortcut help");
  await page.keyboard.press("Escape");
  await expect(dialog).toHaveCount(0);
  await page.keyboard.press("Alt+p");
  await expect(dialog).toHaveCount(1);
  await step("preferences");
  await page.keyboard.press("Escape");
  await expect(dialog).toHaveCount(0);
  return steps;
}

/**
 * With the tenant's record open, every device setting the shell offers is changed from every place
 * it offers it, and changed back: Alt+L, the top bar's language button, the palette's digits
 * action, the language and digits of My preferences (Alt+P) and the navigation pane (Alt+B). Each
 * writes a device key that outlives the person (critic p04 round 12: the journey never ran the
 * shell's own switches while a tenant's record was on screen, so a key that also kept the record
 * passed every judge).
 */
async function switchSettingsOnRecord(page: Page, step: (name: string) => Promise<void>) {
  const html = page.locator("html");
  const record = page.locator("aside h2");
  const palette = page.locator('[role="dialog"].palette');
  await expect(html).toHaveAttribute("lang", "en");
  await expect(html).toHaveAttribute("data-numerals", "latn");
  for (const language of ["ar", "en"]) {
    await page.keyboard.press("Alt+l");
    await expect(html).toHaveAttribute("lang", language);
    await expect(record).toBeVisible();
    await step(`Alt+L on a record (${language})`);
  }
  for (const language of ["ar", "en"]) {
    await page.locator("button.lang-toggle").click();
    await expect(html).toHaveAttribute("lang", language);
    await step(`the language button on a record (${language})`);
  }
  for (const digits of ["arab", "latn"]) {
    await page.keyboard.press("Control+k");
    await expect(palette).toBeVisible();
    await page.keyboard.type("digits");
    await expect(palette.locator('[role="option"]').first()).toContainText(/digits/i);
    await page.keyboard.press("Enter");
    await expect(html).toHaveAttribute("data-numerals", digits);
    await expect(palette).toHaveCount(0);
    await step(`the palette's digits action on a record (${digits})`);
  }
  const preferences = page.locator('[role="dialog"].preferences');
  await page.keyboard.press("Alt+p");
  await expect(preferences).toBeVisible();
  for (const [language, digits] of [["ar", "arab"], ["en", "latn"]] as const) {
    await preferences.locator(`input[name="language"][value="${language}"]`).check();
    await expect(html).toHaveAttribute("lang", language);
    await preferences.locator(`input[name="numerals"][value="${digits}"]`).check();
    await expect(html).toHaveAttribute("data-numerals", digits);
    await step(`My preferences on a record (${language}, ${digits})`);
  }
  await page.keyboard.press("Escape");
  await expect(preferences).toHaveCount(0);
  const app = page.locator(".app");
  const pane = await app.getAttribute("data-nav");
  for (const state of [pane === "open" ? "closed" : "open", pane!]) {
    await page.keyboard.press("Alt+b");
    await expect(app).toHaveAttribute("data-nav", state);
    await step(`the navigation pane on a record (${state})`);
  }
  await expect(record).toBeVisible();
}

test.describe("G1 in the browser: one tab, tenant B then tenant A", () => {
  test("after B signs out, the tab holds nothing of B, and A sees nothing of B on any screen, in storage or in memory", async ({ page }) => {
    test.setTimeout(240_000);
    const bravo = await apiAs(bravoAdmin);
    const alpha = await apiAs(alphaAdmin);
    const bravoToken = `zb${unique()}`;
    const alphaToken = `za${unique()}`;
    const bravoMarker = await createMarkerUser(bravo.context, "gulfsteel.example", bravoToken, "Bravo");
    const alphaMarker = await createMarkerUser(alpha.context, "alnoor.example", alphaToken, "Alpha");
    const markers = [bravoToken, "gulfsteel", "Gulf Steel", "الخليج لتصنيع", bravo.session.tenant.id, bravo.session.user.id, bravoMarker.id];
    const uncached: string[] = [];
    page.on("response", (response) => {
      if (new URL(response.url()).pathname.startsWith("/api/") && !/no-store/.test(response.headers()["cache-control"] ?? ""))
        uncached.push(`${response.status()} ${response.url()}`);
    });

    try {
      // B works in the tab; its markers are on screen while it does (the journey touched B's data).
      await freshStart(page, "en");
      await signIn(page, bravoAdmin);
      const seenByB = new Set<string>();
      const deviceProblems: string[] = [];
      const bravoSteps = await journey(page, bravoToken, async (step) => {
        for (const finding of judge("B", await tabState(page), markers)) seenByB.add(finding.marker);
        deviceProblems.push(...(await deviceKeyProblems(page, `B, ${step}`)));
      });
      expect([...seenByB]).toEqual(expect.arrayContaining([bravoToken, "Gulf Steel"]));
      expect(await heapStrings(page)).toContain(bravoToken);

      // B signs out: a fresh, empty sign-in screen in the same tab.
      await page.getByRole("button", { name: "Sign out" }).click();
      await expect(page.locator('input[name="email"]')).toBeFocused();
      await expect(page.locator('input[name="email"]')).toHaveValue("");
      const findings: Finding[] = [];
      findings.push(...judge("signed out", await tabState(page), markers));
      findings.push(...judge("signed out", { heap: await heapStrings(page) }, markers));
      deviceProblems.push(...(await deviceKeyProblems(page, "signed out")));

      // A works in the same tab: after every step nothing of B, anywhere.
      await signIn(page, alphaAdmin);
      // A leak can also break A's journey (B's answer shown instead of A's): the leak is reported
      // first, then the journey's own failure.
      let broken: unknown = null;
      const alphaSteps = await journey(page, alphaToken, async (step) => {
        findings.push(...judge(step, await tabState(page), markers));
        deviceProblems.push(...(await deviceKeyProblems(page, `A, ${step}`)));
        // A starts on Home: nothing the device kept opens a place of B's for A (CL3b put A on B's
        // record, with B's e-mail in the search box).
        if (step === "signed in") {
          const first = new URL(page.url());
          if (first.pathname + first.search !== "/") deviceProblems.push(`A's first screen after signing in is ${first.pathname + first.search}, not Home`);
        }
      }).catch((error: unknown) => {
        broken = error;
        return [] as string[];
      });
      findings.push(...judge("A, end of journey", { heap: await heapStrings(page) }, markers));
      expect(findings, "tenant B's markers found in tenant A's tab").toEqual([]);
      expect(deviceProblems, "device keys holding more than their setting, or A not starting on Home").toEqual([]);
      if (broken) throw broken;
      const modules = await modulesOf(alpha.context);
      const bravoModules = await modulesOf(bravo.context);
      expect(bravoModules.switchable).toEqual(modules.switchable);
      expect(
        journeyDifferences({ name: "A", steps: alphaSteps, on: modules.on }, { name: "B", steps: bravoSteps, on: bravoModules.on }, modules.switchable),
        "the journeys compared per enabled module set",
      ).toEqual([]);
      expect(uncached, "API responses without Cache-Control: no-store").toEqual([]);
      console.log(`client isolation: ${alphaSteps.length} steps per tenant judged on ${markers.length} markers in ${allCarriers.length} carriers; ${alphaMarker.email} (A) and ${bravoMarker.email} (B)`);
    } finally {
      await bravo.context.delete(`/api/identity/users/${bravoMarker.id}`).catch(() => undefined);
      await alpha.context.delete(`/api/identity/users/${alphaMarker.id}`).catch(() => undefined);
      await bravo.context.dispose();
      await alpha.context.dispose();
    }
  });

  test("after signing out, Back does not bring the signed-out person's screens back", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, bravoAdmin);
    await page.locator('nav.navpane a[href="/identity/users"]').first().click();
    await expect(page.locator("table tbody tr").first()).toBeVisible();
    await page.locator('nav.navpane a[href="/identity/roles"]').first().click();
    await expect(page.locator("table tbody tr").first()).toBeVisible();
    await page.getByRole("button", { name: "Sign out" }).click();
    await expect(page.locator('input[name="email"]')).toBeFocused();
    for (let i = 0; i < 2; i++) {
      await page.goBack();
      await expect(page.locator('input[name="email"]')).toBeFocused();
      await settled(page);
      const state = await tabState(page);
      const { page: html, input, title, url, historyState, cookie, windowName } = state;
      expect(judge(`Back ${i + 1}`, { page: html, input, title, url, historyState, cookie, windowName }, ["gulfsteel", "Gulf Steel", "الخليج لتصنيع"])).toEqual([]);
    }
  });

  test("after B signs out and A signs in, Back through every entry B left in the tab shows A nothing of B", async ({ page }) => {
    test.setTimeout(180_000);
    const bravo = await apiAs(bravoAdmin);
    const token = `zh${unique()}`;
    const bravoMarker = await createMarkerUser(bravo.context, "gulfsteel.example", token, "Bravo");
    const bravoCompanies = (await (await bravo.context.get("/api/tenancy/companies?take=1")).json()) as { items: { id: string }[] };
    const bravoCompany = bravoCompanies.items[0].id;
    const markers = [token, "gulfsteel", "Gulf Steel", "الخليج لتصنيع", bravo.session.tenant.id, bravo.session.user.id, bravoMarker.id, bravoCompany];
    try {
      // B searches its users (the list writes ?q= to the address), opens its marker from the
      // palette (the record's id in the address: /identity/users/<id>?q=<e-mail>), opens its
      // company's report, moves on and signs out.
      await freshStart(page, "en");
      await signIn(page, bravoAdmin);
      await page.locator('nav.navpane a[href="/identity/users"]').first().click();
      const search = page.locator('main input[type="search"]').first();
      await expect(search).toBeVisible();
      await search.click();
      await page.keyboard.type(`Canary ${token}`);
      await expect(page).toHaveURL(new RegExp(`q=Canary(\\+|%20)${token}`));
      const bravoAddresses = [page.url()];
      await page.keyboard.press("Control+k");
      await page.keyboard.type(token);
      const option = page.locator('[role="dialog"].palette [role="option"]', { hasText: token });
      await expect(option).toBeVisible();
      await option.click();
      await expect(page).toHaveURL(new RegExp(bravoMarker.id));
      bravoAddresses.push(page.url());
      await page.keyboard.press("Escape");
      // B opens its company's printed profile: the reports screen keeps the report and B's
      // company id in the address (?report=…&company=<id>).
      await page.goto(`/reports/catalog?report=tenancy.companyProfile&company=${bravoCompany}&run=1`);
      await expect(page.getByTestId("report-document").locator("article")).toBeVisible();
      await expect(page).toHaveURL(new RegExp(`company=${bravoCompany}`));
      bravoAddresses.push(page.url());
      await page.locator('nav.navpane a[href="/identity/roles"]').first().click();
      await expect(page.locator("table tbody tr").first()).toBeVisible();
      // B's addresses carry B's search and record: this test has teeth.
      expect(judge("B's addresses", { url: bravoAddresses.map((u) => decodeURIComponent(u)).join("\n") }, markers).length).toBeGreaterThan(0);
      await page.getByRole("button", { name: "Sign out" }).click();
      await expect(page.locator('input[name="email"]')).toBeFocused();

      // A signs in in the same tab and presses Back until the tab's history is exhausted.
      await signIn(page, alphaAdmin);
      await expect(page.getByRole("navigation", { name: "Main navigation" })).toBeVisible();
      const entries = await page.evaluate(() => history.length);
      const findings: Finding[] = [];
      const visited: string[] = [];
      for (let i = 0; i < entries + 1; i++) {
        await page.goBack({ waitUntil: "load" }).catch(() => null);
        await settled(page);
        if (page.url() === "about:blank") break;
        visited.push(page.url());
        const state = await tabState(page);
        findings.push(...judge(`A, Back ${i + 1}`, state, markers));
        // Still A, never signed out by pressing Back, and never B's workspace.
        await expect(page.getByRole("navigation", { name: "Main navigation" })).toBeVisible();
      }
      expect(findings, `B's markers after A pressed Back (A visited ${visited.join(", ")})`).toEqual([]);
      expect(visited.length, "A went Back through B's entries").toBeGreaterThanOrEqual(4);
      console.log(`history: B left ${bravoAddresses.length} addresses with its search and record; A went Back ${visited.length} times: ${visited.map((u) => new URL(u).pathname + new URL(u).search).join(" ")}`);
    } finally {
      await bravo.context.delete(`/api/identity/users/${bravoMarker.id}`).catch(() => undefined);
      await bravo.context.dispose();
    }
  });

  test("signing out in one tab ends the session in every other tab of the browser at once", async ({ page, context }) => {
    await freshStart(page, "en");
    await signIn(page, bravoAdmin);
    await page.locator('nav.navpane a[href="/identity/users"]').first().click();
    await expect(page.locator("table tbody tr").first()).toBeVisible();
    const other = await context.newPage();
    await other.goto("/");
    await expect(other.getByRole("button", { name: "Sign out" })).toBeVisible();
    await other.getByRole("button", { name: "Sign out" }).click();
    await expect(other.locator('input[name="email"]')).toBeFocused();
    // The first tab did nothing, yet it shows the sign-in screen and nothing of B.
    await expect(page.locator('input[name="email"]')).toBeVisible();
    await settled(page);
    const state = await tabState(page);
    expect(judge("other tab signed out", { page: state.page, input: state.input, title: state.title }, ["gulfsteel", "Gulf Steel", "الخليج لتصنيع"])).toEqual([]);
    await other.close();
  });

  test("the journey's self-test: compared per module set, a screen of a module that is off or a missing step is found, and a leak on a screen only A has is found", async ({ page }) => {
    test.setTimeout(180_000);
    // The comparison, planted: a module on for A only may add A's steps; nothing else may differ.
    const switchable = ["demo"];
    const core = ["signed in", "screen /identity/users", "screen /reports/catalog", 'palette "admin"'];
    const withNotes = ["signed in", "screen /identity/users", "screen /demo/notes", "screen /reports/catalog", 'palette "admin"'];
    const a = (steps: string[], on: string[] = ["demo"]) => ({ name: "A", steps, on });
    const b = (steps: string[], on: string[] = []) => ({ name: "B", steps, on });
    expect(journeyDifferences(a(withNotes), b(core), switchable), "A's own module").toEqual([]);
    expect(journeyDifferences(a(withNotes, []), b(withNotes, []), switchable), "a screen of a module off for both").toHaveLength(2);
    expect(journeyDifferences(a(core), b(withNotes), switchable), "B walks a module that is off for it").toHaveLength(1);
    expect(journeyDifferences(a(withNotes), b(core, ["demo"]), switchable), "same modules, A walks one more screen").toHaveLength(1);
    expect(journeyDifferences(a(core, []), b([...core, "screen /identity/roles"], []), switchable), "same modules, B walks one more core screen").toHaveLength(1);
    expect(journeyDifferences(a([core[0]!, core[2]!, core[1]!, core[3]!]), b(core), switchable), "the same steps in another order").toHaveLength(1);
    expect(journeyDifferences(a(core.slice(0, 3)), b(core), switchable), "A misses a step both have").toHaveLength(1);

    // In the browser: A walks its journey, and on every screen of a module only A has, B's name and
    // workspace id are put on the page (a screen of A's own module showing B's data). Each is found.
    const alpha = await apiAs(alphaAdmin);
    const bravo = await apiAs(bravoAdmin);
    const alphaModules = await modulesOf(alpha.context);
    const bravoModules = await modulesOf(bravo.context);
    const onlyA = alphaModules.on.filter((m) => !bravoModules.on.includes(m));
    expect(onlyA.length, "the seeded A has a module B has off (demo: Team notes)").toBeGreaterThan(0);
    const token = `zj${unique()}`;
    const marker = await createMarkerUser(alpha.context, "alnoor.example", token, "Alpha");
    const bravoMarkers = ["Gulf Steel", bravo.session.tenant.id];
    const planted: string[] = [];
    const findings: Finding[] = [];
    try {
      await freshStart(page, "en");
      await signIn(page, alphaAdmin);
      const steps = await journey(page, token, async (step) => {
        const segment = /^screen \/([^/?#]+)/.exec(step)?.[1];
        if (segment !== undefined && onlyA.includes(segment)) {
          await page.evaluate((text) => {
            const node = document.createElement("span");
            node.id = "planted-leak";
            node.textContent = text;
            document.querySelector("main")!.append(node);
          }, bravoMarkers.join(" "));
          planted.push(step);
        }
        findings.push(...judge(step, await tabState(page), bravoMarkers));
        // Judged on its own step only: the plant does not stay for the next one.
        await page.evaluate(() => document.getElementById("planted-leak")?.remove());
      });
      expect(planted.length, "A walked a screen of its own module").toBeGreaterThan(0);
      expect(steps).toEqual(expect.arrayContaining(planted));
      expect([...new Set(findings.map((f) => f.step))], "B's data is found on each planted screen and nowhere else").toEqual(planted);
      expect(
        journeyDifferences({ name: "A", steps, on: alphaModules.on }, { name: "B", steps, on: bravoModules.on }, alphaModules.switchable),
        "B walking A's journey walks A's module, which is off for B",
      ).toHaveLength(planted.length);
    } finally {
      await alpha.context.delete(`/api/identity/users/${marker.id}`).catch(() => undefined);
      await alpha.context.dispose();
      await bravo.context.dispose();
    }
  });

  test("the judges' self-test: a marker planted in each carrier of the tab is found", async ({ page }) => {
    await freshStart(page, "en");
    await signIn(page, alphaAdmin);
    await expect(page.getByRole("navigation", { name: "Main navigation" })).toBeVisible();
    const token = `zp${unique()}`;
    // Each carrier gets its own marker, so each judge is shown to see its own carrier.
    const marker = (carrier: Carrier) => `${token}-${carrier}`;
    await page.evaluate(async (m) => {
      const node = document.createElement("span");
      node.textContent = m.page;
      document.querySelector("main")!.append(node);
      const input = document.createElement("input");
      input.value = m.input;
      document.querySelector("main")!.append(input);
      document.title = m.title;
      localStorage.setItem("erp.plantedCache", m.localStorage);
      sessionStorage.setItem("erp.plantedDraft", m.sessionStorage);
      await new Promise<void>((resolve, reject) => {
        const open = indexedDB.open("erp-planted", 1);
        open.onupgradeneeded = () => open.result.createObjectStore("rows", { autoIncrement: true });
        open.onerror = () => reject(open.error);
        open.onsuccess = () => {
          const tx = open.result.transaction("rows", "readwrite");
          tx.objectStore("rows").add({ name: m.indexedDB });
          tx.oncomplete = () => {
            open.result.close();
            resolve();
          };
        };
      });
      if (typeof caches !== "undefined") await (await caches.open("erp-planted")).put("/planted", new Response(m.cacheStorage));
      // A module-level cache: only in memory.
      (window as unknown as { plantedCache: Map<string, string> }).plantedCache = new Map([["q", m.heap.split("").join("")]]);
      // What outlives the document: a cookie scoped to a screen's path, window.name, an address
      // in the tab's history and the state of the current entry.
      document.cookie = `erp.plantedRecent=${encodeURIComponent(m.cookie)}; path=/identity; max-age=3600`;
      window.name = m.windowName;
      history.pushState(null, "", `/identity/users?q=${encodeURIComponent(m.url)}`);
      history.replaceState({ planted: m.historyState }, "", window.location.href);
    }, Object.fromEntries(allCarriers.map((c) => [c, marker(c)])));

    const state = await tabState(page);
    const heap = await heapStrings(page);
    const expected: Carrier[] = ["page", "input", "title", "localStorage", "sessionStorage", "indexedDB", "url", "historyState", "windowName"];
    // Cache Storage exists only on secure origins (https or localhost).
    const secure = await page.evaluate(() => window.isSecureContext && typeof caches !== "undefined");
    if (secure) expected.push("cacheStorage");
    for (const carrier of expected) {
      expect(judge("self-test", { [carrier]: state[carrier as Exclude<Carrier, "heap">] }, [marker(carrier)]), `the ${carrier} judge finds its plant`).toHaveLength(1);
    }
    expect(judge("self-test", { heap }, [marker("heap")]), "the heap judge finds a module-level cache").toHaveLength(1);
    // The cookie is scoped to /identity: seen from the screen it was planted on, and by the jar.
    expect(judge("self-test", { cookie: state.cookie }, [marker("cookie")]), "the cookie judge finds its plant").not.toHaveLength(0);

    // The device keys: each with its setting passes the device judge; each with a record's address
    // or a workspace code beside it (CL3b's shape) is found.
    const settings: Record<string, string> = {
      "erp.language": "en",
      "erp.numerals": "latn",
      "erp.navOpen": "1",
      "erp.theme": "dark",
      "erp.density": "compact",
      "erp.passkeyOffer": "0",
      "erp.signInDomains": '{"salt":"0123456789abcdef0123456789abcdef","hashes":["0123456789abcdef"]}',
    };
    expect(reviewedDeviceKeys.map((d) => d.key).sort()).toEqual(Object.keys(settings).sort());
    const kept = await page.evaluate((keys) => Object.fromEntries(keys.map((k) => [k, localStorage.getItem(k)])), Object.keys(settings));
    const place = `/identity/users/0b9e8a4c-31f2-4d6e-9a57-2c4b8e1f6a30?q=${encodeURIComponent(`${token}@gulfsteel.example`)}`;
    for (const [key, value] of Object.entries(settings)) {
      for (const planted of [value, `${value}|${place}`, `${value} gulfsteel`, place]) {
        await page.evaluate(([k, v]) => localStorage.setItem(k, v), [key, planted]);
        expect(await deviceKeyProblems(page, "self-test"), `${key}=${planted}`).toHaveLength(planted === value ? 0 : 1);
      }
      await page.evaluate(([k, v]) => localStorage.setItem(k, v), [key, value]);
    }
    await page.evaluate((entries) => {
      for (const [k, v] of entries) if (v === null) localStorage.removeItem(k);
      else localStorage.setItem(k, v);
    }, Object.entries(kept));
    // CL3b's language key, left for sign-out: the forgetter does not hand it on.
    await page.evaluate((p) => localStorage.setItem("erp.language", `en|${p}`), place);

    // The planted address stays in the tab's history, one entry back.
    await page.evaluate(() => history.pushState(null, "", "/identity/roles"));

    // And signing out clears every stored plant before the next person.
    await page.getByRole("button", { name: "Sign out" }).click();
    await expect(page.locator('input[name="email"]')).toBeFocused();
    const after = await tabState(page);
    const stored = judge(
      "after sign-out",
      { localStorage: after.localStorage, sessionStorage: after.sessionStorage, indexedDB: after.indexedDB, cacheStorage: after.cacheStorage, cookie: after.cookie, windowName: after.windowName, url: after.url, historyState: after.historyState },
      allCarriers.map(marker),
    );
    expect(stored).toEqual([]);
    expect(await deviceKeyProblems(page, "after sign-out")).toEqual([]);
    expect(judge("after sign-out", { localStorage: after.localStorage }, [place, "0b9e8a4c"])).toEqual([]);
    expect(judge("after sign-out", { heap: await heapStrings(page) }, [marker("heap"), marker("page")])).toEqual([]);
    // Back into the planted address (an entry of the identity that has ended): the home address,
    // not the plant.
    await page.goBack().catch(() => null);
    await settled(page);
    const back = await tabState(page);
    expect(judge("Back into the planted entry", { url: back.url, input: back.input, page: back.page, historyState: back.historyState }, allCarriers.map(marker))).toEqual([]);
  });
});
