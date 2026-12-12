import type { RouteDef } from "../../kernel/router";
import { DelegationsPage } from "./DelegationsPage";
import { DemoPage } from "./DemoPage";
import { InboxPage, RequestsPage } from "./InboxPage";
import { RulesPage } from "./RulesPage";

export const routes: RouteDef[] = [
  { path: "/approvals/inbox", titleKey: "approvals.menu.inbox", permission: "approvals.inbox.read", component: InboxPage },
  { path: "/approvals/requests", titleKey: "approvals.menu.requests", permission: "approvals.requests.read", component: RequestsPage },
  { path: "/approvals/rules", titleKey: "approvals.menu.rules", permission: "approvals.rules.read", component: RulesPage },
  { path: "/approvals/delegations", titleKey: "approvals.menu.delegations", permission: "approvals.delegations.read", component: DelegationsPage },
  { path: "/approvals/demo", titleKey: "approvals.menu.demo", permission: "approvals.demo.read", component: DemoPage },
];
