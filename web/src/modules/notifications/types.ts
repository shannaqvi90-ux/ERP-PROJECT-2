/** API shapes of the notifications module (times are ISO 8601 text). */

export type ListPage<T> = { items: T[]; total: number; next?: string | null };

/** A row of the caller's notifications (its keys are the list's column keys). */
export type NotificationRow = {
  id: string;
  titleEn: string;
  titleAr: string;
  bodyEn: string;
  bodyAr: string;
  notificationKind: string;
  link: string | null;
  recordType: string | null;
  recordId: string | null;
  isRead: boolean;
  createdAt: string;
  readAt: string | null;
  version: number;
};

export type MailRow = {
  id: string;
  mailSubject: string;
  mailTo: string;
  deliveryState: "caught" | "sent" | "failed";
  mailKind: string;
  language: "en" | "ar";
  transport: string;
  sentAt: string;
  version: number;
};

export type Mail = {
  id: string;
  subject: string;
  body: string;
  toAddress: string;
  language: "en" | "ar";
  kind: string;
  status: "caught" | "sent" | "failed";
  transport: string;
  errorText: string | null;
  sentAt: string;
  caught: boolean;
};

export type Preference = {
  kind: string;
  nameEn: string;
  nameAr: string;
  descriptionEn: string | null;
  descriptionAr: string | null;
  required: boolean;
  hasInApp: boolean;
  inApp: boolean;
  email: boolean;
};

/** Sent when the unread count may have changed (a notification was read, or something that sends one was done). */
export const notificationsChanged = "erp:notifications-changed";
