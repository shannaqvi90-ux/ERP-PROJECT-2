import "./notifications.css";
import type { ModuleExtensions } from "../../kernel/extensions";
import { NotificationBell } from "./Bell";

/**
 * What the notifications module adds to the shell: the bell with its unread count in the top bar (Alt+U opens it; the Notifications
 * screen has no go-to letter, I belongs to the webhooks); the sent e-mail is G then Z for those who may open the catcher.
 */
export const extensions: ModuleExtensions = {
  topbar: [{ key: "notifications.bell", order: 90, permission: "notifications.inbox.read", component: NotificationBell }],
  goTo: [
    { key: "notifications.mail", menu: "notifications.mail", code: "KeyZ" },
  ],
};
