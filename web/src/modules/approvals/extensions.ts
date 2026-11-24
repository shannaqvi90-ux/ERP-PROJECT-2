import { ApprovalsHomeCard } from "./home";
import "./approvals.css";
import { api } from "../../kernel/api";
import type { ModuleExtensions } from "../../kernel/extensions";
import { recordPath } from "../../kernel/router";
import type { ListPage, RequestRow } from "./types";

/**
 * What approvals adds to the shell: a home card with what waits for the user's approval (each a link that opens the request, ready to
 * decide), G then K for the inbox and G then Q for every request, G then V for the rules, G then D for the stand-ins and G then P for the
 * demo purchase requests; from anywhere a rule or a stand-in added; and in the command palette the requests by record, kind or
 * who sent them, each opened in its list with its panel.
 */
export const extensions: ModuleExtensions = {
  home: [{ key: "approvals.home", order: 10, permission: "approvals.inbox.read", component: ApprovalsHomeCard }],
  actions: [
    { key: "approvals.rules.new", labelKey: "approvals.rule.new", keywordsKey: "approvals.rule.newKeywords", permission: "approvals.rules.create", path: "/approvals/rules", command: "approvals.rules.new" },
    { key: "approvals.delegations.new", labelKey: "approvals.delegation.new", keywordsKey: "approvals.delegation.newKeywords", permission: "approvals.delegations.manage", path: "/approvals/delegations", command: "approvals.delegations.new" },
    { key: "approvals.demo.new", labelKey: "approvals.demo.new", keywordsKey: "approvals.demo.newKeywords", permission: "approvals.demo.create", path: "/approvals/demo", command: "approvals.demo.new" },
  ],
  goTo: [
    { key: "approvals.inbox", menu: "approvals.inbox", code: "KeyK" },
    { key: "approvals.requests", menu: "approvals.requests", code: "KeyQ" },
    { key: "approvals.rules", menu: "approvals.rules", code: "KeyV" },
    { key: "approvals.delegations", menu: "approvals.delegations", code: "KeyD" },
    { key: "approvals.demo", menu: "approvals.demo", code: "KeyP" },
  ],
  palette: [
    {
      key: "approvals.requests",
      labelKey: "approvals.palette.requests",
      permission: "approvals.requests.read",
      minLength: 3,
      search: async (query, { language, signal }) => {
        const params = new URLSearchParams({ search: query, take: "5" });
        const page = await api<ListPage<RequestRow>>("GET", `/api/approvals/requests?${params}`, undefined, { signal });
        return {
          total: page.total,
          items: page.items.map((r) => ({
            id: r.id,
            title: language === "ar" ? r.recordTitleAr || r.recordTitleEn : r.recordTitleEn || r.recordTitleAr,
            subtitle: r.requestStatus,
            path: recordPath("/approvals/requests", r.id, `${new URLSearchParams({ q: query })}`),
          })),
        };
      },
      showAll: (query) => `/approvals/requests?${new URLSearchParams({ q: query })}`,
    },
  ],
};
