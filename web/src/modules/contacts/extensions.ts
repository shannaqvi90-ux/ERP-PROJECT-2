import { ContactsHomeCard } from "./home";
import { api } from "../../kernel/api";
import type { ModuleExtensions } from "../../kernel/extensions";
import { copyValue, openExternal, telAddress } from "../../kernel/recordActions";
import { recordPath } from "../../kernel/router";
import { contactName, contactsPath, type ContactRow, type ListPage } from "./types";

/**
 * What the contacts module adds to the shell: in the command palette, contacts themselves (found by
 * name in either script, e-mail, number, reference or tax number, best match first; Enter opens the
 * contact's form), New contact and the list printed or exported from anywhere; and G then O opens
 * Contacts.
 */
export const extensions: ModuleExtensions = {
  home: [{ key: "contacts.home", order: 10, permission: "contacts.contacts.read", component: ContactsHomeCard }],
  actions: [
    {
      key: "contacts.contacts.new",
      labelKey: "contacts.contact.new",
      keywordsKey: "contacts.action.newKeywords",
      permission: "contacts.contacts.create",
      path: contactsPath,
      command: "contacts.screen.new",
    },
    { key: "contacts.contacts.print", labelKey: "contacts.action.printList", keywordsKey: "contacts.action.printKeywords", permission: "contacts.contacts.read", path: contactsPath, command: "lists.print" },
  ],
  goTo: [{ key: "contacts.contacts", menu: "contacts.contacts", code: "KeyO" }],
  palette: [
    {
      key: "contacts.contacts",
      labelKey: "contacts.menu.contacts",
      permission: "contacts.contacts.read",
      minLength: 2,
      search: async (query, { language, signal }) => {
        const params = new URLSearchParams({ search: query, take: "5" });
        const page = await api<ListPage<ContactRow>>("GET", `/api/contacts/contacts?${params}`, undefined, { signal });
        return {
          total: page.total,
          items: page.items.map((c) => ({
            id: c.id,
            title: contactName(c, language),
            subtitle: [c.code, c.kind === "person" ? contactName({ nameEn: c.organisationName ?? "", nameAr: c.organisationNameAr ?? "" }, language) : null, c.email ?? c.mobile ?? c.phone]
              .filter(Boolean)
              .join(" · "),
            path: recordPath(contactsPath, c.id, `${new URLSearchParams({ q: query })}`),
            data: { email: c.email, phone: c.mobile ?? c.phone, trn: c.taxRegistrationNumber ?? null, active: c.isActive },
          })),
        };
      },
      showAll: (query) => `${contactsPath}?${new URLSearchParams({ q: query })}`,
      type: "contacts.contacts",
    },
  ],
  // Tab on a contact found in the command palette: write to it, call it, copy its tax number or
  // e-mail address, archive or restore it (the form's own command, for those who may), besides its
  // history and files (the record panels).
  recordActions: [
    {
      key: "contacts.record.email",
      type: "contacts.contacts",
      labelKey: "contacts.record.email",
      keywordsKey: "contacts.record.emailKeywords",
      permission: "contacts.contacts.read",
      when: (r) => Boolean(r.data?.email),
      run: (r) => openExternal(`mailto:${String(r.data!.email)}`),
    },
    {
      key: "contacts.record.call",
      type: "contacts.contacts",
      labelKey: "contacts.record.call",
      keywordsKey: "contacts.record.callKeywords",
      permission: "contacts.contacts.read",
      when: (r) => Boolean(r.data?.phone),
      run: (r) => openExternal(telAddress(String(r.data!.phone))),
    },
    {
      key: "contacts.record.copyTrn",
      type: "contacts.contacts",
      labelKey: "contacts.record.copyTrn",
      keywordsKey: "contacts.record.copyTrnKeywords",
      permission: "contacts.contacts.read",
      when: (r) => Boolean(r.data?.trn),
      run: (r, { language }) => copyValue(String(r.data!.trn), language),
    },
    {
      key: "contacts.record.copyEmail",
      type: "contacts.contacts",
      labelKey: "contacts.record.copyEmail",
      permission: "contacts.contacts.read",
      when: (r) => Boolean(r.data?.email),
      run: (r, { language }) => copyValue(String(r.data!.email), language),
    },
    {
      key: "contacts.record.archive",
      type: "contacts.contacts",
      labelKey: "contacts.record.archive",
      permission: "contacts.contacts.archive",
      when: (r) => r.data?.active === true,
      command: "contacts.contact.archive",
    },
    {
      key: "contacts.record.restore",
      type: "contacts.contacts",
      labelKey: "contacts.record.restore",
      permission: "contacts.contacts.archive",
      when: (r) => r.data?.active === false,
      command: "contacts.contact.restore",
    },
  ],
};
