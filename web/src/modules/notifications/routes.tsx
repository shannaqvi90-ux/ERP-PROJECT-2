import type { RouteDef } from "../../kernel/router";
import { InboxPage } from "./InboxPage";
import { MailPage } from "./MailPage";
import { PreferencesPage } from "./PreferencesPage";

export const routes: RouteDef[] = [
  { path: "/notifications/inbox", titleKey: "notifications.menu.inbox", permission: "notifications.inbox.read", component: InboxPage },
  { path: "/notifications/preferences", titleKey: "notifications.menu.preferences", permission: "notifications.preferences.read", component: PreferencesPage },
  { path: "/notifications/mail", titleKey: "notifications.menu.mail", permission: "notifications.mail.inspect", component: MailPage },
];
