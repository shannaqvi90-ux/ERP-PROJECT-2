import { IdentityHomeCard } from "./home";
import { LookSync } from "./LookSync";
import { api } from "../../kernel/api";
import type { ModuleExtensions } from "../../kernel/extensions";
import { copyValue, openExternal } from "../../kernel/recordActions";
import { recordPath } from "../../kernel/router";

type UserRow = { id: string; email: string; displayName: string; displayNameAr?: string | null; lastSignInAt?: string | null; isActive?: boolean };
type RoleRow = { id: string; nameEn: string; nameAr: string; isSystem?: boolean; permissions?: string[] };

/** The command palette finds users by name or e-mail, and roles by their English or Arabic name,
 * for those allowed to see them; opens the one chosen in its list (narrowed to it, its record
 * open), and leads to the list narrowed to every match. From anywhere it starts a new user or a new
 * role, or prints or exports either list, for those whose roles allow it: each action opens its
 * screen and runs the screen's own command (the one its button and key run). */
export const extensions: ModuleExtensions = {
  // Saves the theme and density the user chooses to their user; draws nothing.
  status: [{ key: "identity.look", order: 900, permission: "identity.profile.update", component: LookSync }],
  home: [{ key: "identity.home", order: 20, permission: "identity.users.read", component: IdentityHomeCard }],
  actions: [
    { key: "identity.users.new", labelKey: "identity.users.new", keywordsKey: "identity.action.newUserKeywords", permission: "identity.users.create", path: "/identity/users", command: "identity.users.new" },
    { key: "identity.roles.new", labelKey: "identity.roles.new", keywordsKey: "identity.action.newRoleKeywords", permission: "identity.roles.create", path: "/identity/roles", command: "identity.roles.new" },
    { key: "identity.users.print", labelKey: "identity.action.printUsers", keywordsKey: "identity.action.printKeywords", permission: "identity.users.read", path: "/identity/users", command: "lists.print" },
    // Commands of one record, from anywhere: the list opens and asks for the record; the command
    // runs once the record chosen offers it (only when its own conditions hold, as its button).
    {
      key: "identity.roles.copy",
      labelKey: "identity.action.copyRole",
      keywordsKey: "identity.action.copyRoleKeywords",
      permission: "identity.roles.create",
      path: "/identity/roles",
      command: "identity.roles.copy",
      pick: "identity.action.copyRolePick",
    },
    {
      key: "identity.users.history",
      labelKey: "identity.action.history",
      keywordsKey: "identity.action.historyKeywords",
      permission: "identity.signIns.read",
      path: "/identity/users",
      command: "forms.tab.history",
      pick: "identity.action.historyPick",
    },
    {
      key: "identity.users.unblock",
      labelKey: "identity.action.unblock",
      keywordsKey: "identity.action.unblockKeywords",
      permission: "identity.users.update",
      requires: ["identity.signIns.read"],
      path: "/identity/users",
      command: "forms.tab.history",
      then: "identity.users.unblock",
      pick: "identity.action.unblockPick",
    },
    { key: "identity.roles.print", labelKey: "identity.action.printRoles", keywordsKey: "identity.action.printKeywords", permission: "identity.roles.read", path: "/identity/roles", command: "lists.print" },
  ],
  // G, then U, R or M opens Users, Roles or My account from anywhere (the shell's go-to keys).
  goTo: [
    { key: "identity.users", menu: "identity.users", code: "KeyU" },
    { key: "identity.roles", menu: "identity.roles", code: "KeyR" },
    { key: "identity.me", menu: "identity.me", code: "KeyM" },
  ],
  palette: [
    {
      key: "identity.users",
      labelKey: "identity.menu.users",
      permission: "identity.users.read",
      minLength: 2,
      search: async (query, { language, signal }) => {
        const params = new URLSearchParams({ search: query, take: "5" });
        const page = await api<{ items: UserRow[]; total?: number }>("GET", `/api/identity/users?${params}`, undefined, { signal });
        return {
          total: page.total,
          items: page.items.map((u) => ({
            id: u.id,
            // The name the users list shows in the screen's language (critic p18 round 9: Arabic screens
            // named users, and every action on them, in English).
            title: (language === "ar" && u.displayNameAr) || u.displayName,
            subtitle: u.email,
            // The users list narrowed to this user, with the user's details open.
            path: recordPath("/identity/users", u.id, `${new URLSearchParams({ q: u.email })}`),
            data: { email: u.email, signedIn: u.lastSignInAt === undefined ? undefined : u.lastSignInAt !== null },
          })),
        };
      },
      showAll: (query) => `/identity/users?${new URLSearchParams({ q: query })}`,
      type: "identity.users",
    },
    {
      key: "identity.roles",
      labelKey: "identity.menu.roles",
      permission: "identity.roles.read",
      minLength: 2,
      search: async (query, { language, signal }) => {
        const params = new URLSearchParams({ search: query, take: "5" });
        const page = await api<{ items: RoleRow[]; total?: number }>("GET", `/api/identity/roles?${params}`, undefined, { signal });
        return {
          total: page.total,
          items: page.items.map((r) => {
            // The name in the screen's language first, the other language's beside it.
            const [first, second] = language === "ar" ? [r.nameAr || r.nameEn, r.nameEn] : [r.nameEn || r.nameAr, r.nameAr];
            return {
              id: r.id,
              title: first,
              subtitle: second && second !== first ? second : undefined,
              path: recordPath("/identity/roles", r.id, `${new URLSearchParams({ q: first })}`),
              data: { system: r.isSystem, permissions: r.permissions },
            };
          }),
        };
      },
      showAll: (query) => `/identity/roles?${new URLSearchParams({ q: query })}`,
      type: "identity.roles",
    },
  ],
  // Tab on a user or a role found in the command palette: what the record's own form offers, run
  // there for that record (its own checks decide, as for its buttons), and the user's e-mail.
  recordActions: [
    {
      key: "identity.record.reset",
      type: "identity.users",
      labelKey: "identity.record.reset",
      keywordsKey: "identity.action.resetKeywords",
      permission: "identity.users.resetPassword",
      when: (r, { userId }) => r.id !== userId,
      command: "identity.users.reset",
    },
    {
      key: "identity.record.signOut",
      type: "identity.users",
      labelKey: "identity.record.signOut",
      keywordsKey: "identity.record.signOutKeywords",
      permission: "identity.users.update",
      when: (r, { userId }) => r.id !== userId,
      command: "identity.users.signOutEverywhere",
    },
    {
      key: "identity.record.history",
      type: "identity.users",
      labelKey: "identity.record.history",
      keywordsKey: "identity.action.historyKeywords",
      permission: "identity.signIns.read",
      command: "forms.tab.history",
    },
    {
      key: "identity.record.delete",
      type: "identity.users",
      labelKey: "identity.record.delete",
      permission: "identity.users.delete",
      // Only someone who has never signed in can be deleted (the others are made inactive).
      when: (r, { userId }) => r.id !== userId && r.data?.signedIn === false,
      command: "identity.users.delete",
    },
    {
      key: "identity.record.email",
      type: "identity.users",
      labelKey: "identity.record.email",
      permission: "identity.users.read",
      when: (r) => Boolean(r.data?.email),
      run: (r) => openExternal(`mailto:${String(r.data!.email)}`),
    },
    {
      key: "identity.record.copyEmail",
      type: "identity.users",
      labelKey: "identity.record.copyEmail",
      permission: "identity.users.read",
      when: (r) => Boolean(r.data?.email),
      run: (r, { language }) => copyValue(String(r.data!.email), language),
    },
    {
      key: "identity.record.copyRole",
      type: "identity.roles",
      labelKey: "identity.record.copyRole",
      keywordsKey: "identity.action.copyRoleKeywords",
      permission: "identity.roles.create",
      // A role that grants more than the user holds cannot be copied by them.
      when: (r, { can }) => !Array.isArray(r.data?.permissions) || (r.data!.permissions as string[]).every(can),
      command: "identity.roles.copy",
    },
    {
      key: "identity.record.deleteRole",
      type: "identity.roles",
      labelKey: "identity.record.deleteRole",
      permission: "identity.roles.delete",
      when: (r, { can }) => r.data?.system !== true && (!Array.isArray(r.data?.permissions) || (r.data!.permissions as string[]).every(can)),
      command: "identity.roles.delete",
    },
  ],
};
