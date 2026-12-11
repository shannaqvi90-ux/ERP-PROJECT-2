import type { ModuleExtensions } from "../../kernel/extensions";
import "./integrations.css";

/**
 * What the integrations module adds to the shell: G then P opens the API reference, G then T the API tokens,
 * G then I the webhooks and G then D their deliveries; from anywhere a token or a webhook can be added (the screens' own Alt+N).
 */
export const extensions: ModuleExtensions = {
  actions: [
    { key: "integrations.tokens.new", labelKey: "integrations.action.newToken", keywordsKey: "integrations.action.newTokenKeywords", permission: "integrations.tokens.create", path: "/integrations/tokens", command: "integrations.tokens.new" },
    { key: "integrations.webhooks.new", labelKey: "integrations.action.newWebhook", keywordsKey: "integrations.action.newWebhookKeywords", permission: "integrations.webhooks.create", path: "/integrations/webhooks", command: "integrations.webhooks.new" },
  ],
  goTo: [
    { key: "integrations.tokens", menu: "integrations.tokens", code: "KeyT" },
    { key: "integrations.webhooks", menu: "integrations.webhooks", code: "KeyI" },
    { key: "integrations.deliveries", menu: "integrations.deliveries", code: "KeyD" },
    { key: "integrations.api", menu: "integrations.api", code: "KeyP" },
  ],
};
