import { expect, test, type Page } from "@playwright/test";

/** Demo sign-ins seeded by `./erp up` (see README). */
export const password = process.env.ERP_DEMO_PASSWORD ?? "Demo-Pass-2026";

/**
 * The named demo people THIS worker signs in as. The suite runs with ERP_E2E_WORKERS Playwright
 * workers (2 in ./erp verify, owner decision #80) and the verify stack seeds one set of the named
 * people per worker (Erp:Seed:WorkerUsers): the first worker is admin@... ("Mariam Al Mansoori"),
 * the second w2.chief@... ("Noura Ketbi 2"), and so on, with the same roles, companies and
 * languages (SeedPlan.PersonLocal and IdentitySeeder hold the same table). So one worker's
 * sign-ins, preferences, working company, saved views and passkeys never meet another's, and no
 * search for a first-set person (by address or name) finds another set's.
 */
const people = {
  admin: { local: "admin", other: "chief", name: "Mariam Al Mansoori", nameAr: "مريم المنصوري", otherName: "Noura Ketbi", otherNameAr: "نورة الكتبي" },
  adminArabic: { local: "admin.ar", other: "chief.ar", name: "Fatima Al Zaabi", nameAr: "فاطمة الزعابي", otherName: "Shamma Nuaimi", otherNameAr: "شمة النعيمي" },
  viewer: { local: "viewer", other: "reader", name: "Omar Haddad", nameAr: "عمر حداد", otherName: "Khalid Rahman", otherNameAr: "خالد رحمن" },
  noAccess: { local: "noaccess", other: "guest", name: "Layla Nasser", nameAr: "ليلى ناصر", otherName: "Salma Yousef", otherNameAr: "سلمى يوسف" },
  accountant: { local: "accountant", other: "bookkeeper", name: "Hessa Al Suwaidi", nameAr: "حصة السويدي", otherName: "Aisha Marri", otherNameAr: "عائشة المري" },
} as const;
type Person = keyof typeof people;

/** This worker's set of named people: 1 for the first worker, 2 for the second, ... (read inside a test). */
const peopleSet = () => test.info().parallelIndex + 1;

/** This worker's address of a named person, in the first workspace or another. */
export function person(who: Person, domain = "alnoor.example"): string {
  const set = peopleSet();
  return set > 1 ? `w${set}.${people[who].other}@${domain}` : `${people[who].local}@${domain}`;
}

/** This worker's name of a named person, in English or Arabic. */
export function personName(who: Person, language: "en" | "ar" = "en"): string {
  const set = peopleSet();
  const p = people[who];
  if (set === 1) return language === "ar" ? p.nameAr : p.name;
  return `${language === "ar" ? p.otherNameAr : p.otherName} ${set}`;
}

/** The people this worker signs in as (its own set). */
export const users = {
  get admin() {
    return person("admin");
  },
  get adminArabic() {
    return person("adminArabic");
  },
  get viewer() {
    return person("viewer");
  },
  get noAccess() {
    return person("noAccess");
  },
  /** Holds roles per company (manages the first, reads the second). */
  get accountant() {
    return person("accountant");
  },
  /** The second workspace's administrator. */
  get gulfsteelAdmin() {
    return person("admin", "gulfsteel.example");
  },
};

/**
 * The first set's people as RECORDS: a test that looks a seeded person up (by address or name, as
 * "viewer@alnoor" or "haddad omar viewer") and checks what it found means these, whichever worker
 * it runs in. Only read, never changed.
 */
export const seeded = {
  admin: "admin@alnoor.example",
  adminArabic: "admin.ar@alnoor.example",
  viewer: "viewer@alnoor.example",
  noAccess: "noaccess@alnoor.example",
  accountant: "accountant@alnoor.example",
} as const;

export async function freshStart(page: Page, language: "en" | "ar" = "en") {
  await page.goto("/");
  await page.evaluate((lang) => {
    localStorage.clear();
    localStorage.setItem("erp.language", lang);
  }, language);
  await page.goto("/");
  // The sign-in screen is ready for the keyboard: the e-mail field has focus.
  await expect(page.locator('input[name="email"]')).toBeFocused();
}

/**
 * The server allows 30 sign-in requests a minute from one client (Erp:RateLimits:SignInPerMinute).
 * Behind the verify stack's shared gateway address each account typed is a client of its own, and
 * each worker signs in as its own named people (see `person`), so each worker keeps its own budget. The helper
 * keeps its own sign-ins under that budget, with room for the few tests that sign in by hand, so a
 * long suite never meets the limit; the limit itself is tested by the gate suite.
 */
// 20 of the 30: room for the sign-ins some tests send by hand (an API client, a passkey the screen
// asks for), so a minute holding many paced sign-ins never meets the limit.
const signInBudget = 20;
const signInWindowMs = 61_000;
const recentSignIns: number[] = [];

export async function paceSignIn(page: Page) {
  for (;;) {
    const now = Date.now();
    while (recentSignIns.length > 0 && now - recentSignIns[0]! >= signInWindowMs) recentSignIns.shift();
    if (recentSignIns.length < signInBudget) break;
    const wait = signInWindowMs - (now - recentSignIns[0]!) + 50;
    // The pause is the budget's, not the test's: the test keeps its own time limit on top.
    test.info().setTimeout(test.info().timeout + wait);
    await page.waitForTimeout(wait);
  }
  recentSignIns.push(Date.now());
}

/** Keyboard-only sign-in: type the e-mail, Tab, type the password, Enter. */
export async function signIn(page: Page, email: string, secret = password) {
  const emailField = page.locator('input[name="email"]');
  await expect(emailField).toBeFocused();
  await paceSignIn(page);
  await page.keyboard.type(email);
  await page.keyboard.press("Tab");
  await page.keyboard.type(secret);
  await page.keyboard.press("Enter");
}
