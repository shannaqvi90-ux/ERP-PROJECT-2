import { afterEach, describe, expect, it, vi } from "vitest";
import { extensions } from "../../kernel/extensions";
import { mockFetch } from "../../test/render";

// Critic p18 round 9: Ctrl K named users in English on Arabic screens ("حذف Majid Anil Pillai"), while
// the users list showed their Arabic names. The palette names a user as the list does.
describe("the command palette names users in the screen's language", () => {
  afterEach(() => vi.unstubAllGlobals());
  const users = [
    { id: "u1", email: "majid@alnoor.example", displayName: "Majid Anil Pillai", displayNameAr: "ماجد أنيل بيلاي", lastSignInAt: null, isActive: true },
    { id: "u2", email: "omar@alnoor.example", displayName: "Omar Haddad", displayNameAr: null, lastSignInAt: "2026-12-01T08:00:00Z", isActive: true },
  ];

  for (const [language, first] of [
    ["ar", "ماجد أنيل بيلاي"],
    ["en", "Majid Anil Pillai"],
  ] as const) {
    it(`in ${language}: the Arabic name on Arabic screens, the English one otherwise, and the English one where no Arabic name is held`, async () => {
      const source = extensions.palette.find((s) => s.key === "identity.users")!;
      mockFetch((_method, url) => (url.startsWith("/api/identity/users?") ? { status: 200, body: { items: users, total: 2 } } : { status: 404, body: {} }));
      const result = (await source.search("ma", { language, signal: new AbortController().signal })) as { items: { title: string; subtitle?: string }[] };
      expect(result.items.map((i) => i.title)).toEqual([first, "Omar Haddad"]);
      expect(result.items[0]!.subtitle).toBe("majid@alnoor.example");
    });
  }
});
