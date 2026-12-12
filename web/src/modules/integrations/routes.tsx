import type { RouteDef } from "../../kernel/router";
import { ApiReferencePage } from "./ApiReferencePage";
import { DeliveriesPage } from "./DeliveriesPage";
import { TokensPage } from "./TokensPage";
import { WebhooksPage } from "./WebhooksPage";

export const routes: RouteDef[] = [
  { path: "/integrations/tokens", titleKey: "integrations.menu.tokens", permission: "integrations.tokens.read", component: TokensPage },
  { path: "/integrations/webhooks", titleKey: "integrations.menu.webhooks", permission: "integrations.webhooks.read", component: WebhooksPage },
  { path: "/integrations/deliveries", titleKey: "integrations.menu.deliveries", permission: "integrations.deliveries.read", component: DeliveriesPage },
  // The API reference describes public routes only (the description is served to anyone); the screen is for those who manage integrations.
  { path: "/integrations/api", titleKey: "integrations.menu.api", permission: "integrations.tokens.read", component: ApiReferencePage },
];
