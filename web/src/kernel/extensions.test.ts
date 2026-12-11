import { describe, expect, it } from "vitest";
import { allowed, collectExtensions, extensions } from "./extensions";
import { matchRoute } from "./router";

const Noop = () => null;

describe("shell extension points", () => {
  it("gathers every module's contributions in order", () => {
    const all = collectExtensions({
      "../modules/tenancy/extensions.tsx": { extensions: { topbar: [{ key: "tenancy.company", order: 20, component: Noop }] } },
      "../modules/identity/extensions.ts": { extensions: { topbar: [{ key: "identity.x", order: 10, component: Noop }], status: [{ key: "identity.s", component: Noop }] } },
    });
    expect(all.topbar.map((i) => i.key)).toEqual(["identity.x", "tenancy.company"]);
    expect(all.status.map((i) => i.key)).toEqual(["identity.s"]);
  });

  it("keeps each module in its own namespace", () => {
    expect(() =>
      collectExtensions({ "../modules/tenancy/extensions.tsx": { extensions: { topbar: [{ key: "identity.company", component: Noop }] } } }),
    ).toThrow(/must start with "tenancy\."/);
    expect(() =>
      collectExtensions({ "../modules/tenancy/extensions.tsx": { extensions: { status: [{ key: "tenancy.a", component: Noop }, { key: "tenancy.a", component: Noop }] } } }),
    ).toThrow(/twice/);
  });

  it("offers an item only to users whose roles grant its permission", () => {
    const items = [{ key: "a" }, { key: "b", permission: "x.y.read" }];
    expect(allowed(items, () => false).map((i) => i.key)).toEqual(["a"]);
    expect(allowed(items, (p) => p === "x.y.read").map((i) => i.key)).toEqual(["a", "b"]);
  });

  it("finds the modules' real contributions, each guarded by a permission", () => {
    expect(extensions.palette.length).toBeGreaterThan(0);
    for (const source of extensions.palette) expect(source.permission).toBeTruthy();
  });

  it("guards every home card with a permission, so a user without it gets neither the card nor its requests", () => {
    expect(extensions.home.length).toBeGreaterThan(0);
    for (const card of extensions.home) expect(card.permission, card.key).toBeTruthy();
    expect(extensions.home.find((c) => c.key === "identity.home")?.permission).toBe("identity.users.read");
    expect(extensions.home.find((c) => c.key === "contacts.home")?.permission).toBe("contacts.contacts.read");
    expect(extensions.home.find((c) => c.key === "jobs.home")?.permission).toBe("jobs.jobs.read");
  });

  // Gate backlog row 22 (plant P2b removed the identity card's permission and these tests passed):
  // whatever card a module adds, it is guarded by the permission of the screens its figures count
  // and lead to, so a user who may not open those screens gets neither the card nor its requests.
  it("guards every module's home card with the permission of every screen its figures lead to", () => {
    const sources = import.meta.glob("../modules/*/home.tsx", { query: "?raw", import: "default", eager: true }) as Record<string, string>;
    let checked = 0;
    for (const [path, text] of Object.entries(sources)) {
      const module = /modules\/([^/]+)\//.exec(path)![1]!;
      const card = extensions.home.find((c) => c.key.startsWith(`${module}.`));
      expect(card, `${module}'s home.tsx is registered as a home card`).toBeDefined();
      for (const [, target] of text.matchAll(/path:\s*"([^"]+)"/g)) {
        const route = matchRoute(target!.split("?")[0]!);
        expect(route?.permission, `${module}: ${target} is a screen with a permission`).toBeTruthy();
        expect(card!.permission, `${module}: its card leads to ${target}`).toBe(route!.permission);
        checked++;
      }
    }
    expect(checked).toBeGreaterThanOrEqual(3);
  });

  // Gate backlog row 23 (plant P2c removed actPermission from "Users who never signed in" and the
  // tests passed, so a read-only user was told those users were work waiting for them): every figure
  // a home card marks as needing attention names the permission that acts on it, a permission of its
  // own module that is not the card's read permission. One that only reads is told nothing is waiting.
  it("names, on every figure that asks for attention, the permission that acts on it (not the one that reads it)", () => {
    const sources = import.meta.glob("../modules/*/home.tsx", { query: "?raw", import: "default", eager: true }) as Record<string, string>;
    let checked = 0;
    for (const [path, text] of Object.entries(sources)) {
      const module = /modules\/([^/]+)\//.exec(path)![1]!;
      const card = extensions.home.find((c) => c.key.startsWith(`${module}.`));
      for (const [figure] of text.matchAll(/\{[^{}]*\battention:\s*true[^{}]*\}/g)) {
        const key = /key:\s*"([^"]+)"/.exec(figure)?.[1] ?? figure.slice(0, 60);
        const act = /actPermission:\s*"([^"]+)"/.exec(figure)?.[1];
        expect(act, `${module}: the figure ${key} asks for attention and names no actPermission`).toBeTruthy();
        expect(act!.startsWith(`${module}.`), `${module}: ${key} acts under ${act}, a permission of another module`).toBe(true);
        expect(act, `${module}: ${key} acts under the permission that only reads it`).not.toBe(card?.permission);
        expect(act!.endsWith(".read"), `${module}: ${key} acts under a read permission (${act})`).toBe(false);
        checked++;
      }
    }
    // The identity card's "Users who never signed in" and the jobs card's "Failed jobs" at least.
    expect(checked).toBeGreaterThanOrEqual(2);
  });

  it("refuses a record action with no permission, with both or neither of a command and a run, or for a kind no palette source finds", () => {
    const source = { key: "tenancy.a", labelKey: "x", permission: "tenancy.a.read", minLength: 1, search: async () => [], type: "tenancy.a" };
    const action = { key: "tenancy.act", type: "tenancy.a", labelKey: "x", permission: "tenancy.a.update", command: "tenancy.do" };
    const load = (recordActions: object[]) => collectExtensions({ "../modules/tenancy/extensions.tsx": { extensions: { palette: [source], recordActions } as never } });
    expect(load([action]).recordActions).toHaveLength(1);
    expect(() => load([{ ...action, permission: "" }])).toThrow(/names no permission/);
    expect(() => load([{ ...action, run: () => undefined }])).toThrow(/either run a command/);
    expect(() => load([{ ...action, command: undefined }])).toThrow(/either run a command/);
    expect(() => load([{ ...action, type: "tenancy.b" }])).toThrow(/no command palette source finds/);
    expect(() => load([{ ...action, key: "identity.act" }])).toThrow(/must start with "tenancy\."/);
  });
});
