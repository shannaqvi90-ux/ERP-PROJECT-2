/** API shapes of the integrations module (times are ISO 8601 text). */

export type TokenState = "active" | "revoked" | "expired" | "ended";

export type TokenRow = {
  id: string;
  tokenName: string;
  tokenHint: string;
  state: TokenState;
  expiresAt: string;
  revokedAt: string | null;
  permissionCount: number;
  createdAt: string;
  version: number;
  canRevoke: boolean;
};

export type Token = {
  id: string;
  tokenName: string;
  tokenHint: string;
  state: TokenState;
  expiresAt: string;
  revokedAt: string | null;
  userId: string;
  userName: string | null;
  permissions: string[];
  createdAt: string;
  version: number;
  canRevoke: boolean;
};

export type CreatedToken = { token: Token; secret: string };

export type GrantablePermission = { key: string; module: string; label: string; moduleLabel: string; resource: string; action: string; resourceLabel: string };

export type Webhook = {
  id: string;
  webhookName: string;
  url: string;
  events: string[];
  isActive: boolean;
  secretVersion: number;
  createdAt: string;
  updatedAt: string;
  version: number;
  canUpdate: boolean;
  canDelete: boolean;
};

export type WebhookSecret = { webhook: Webhook; secret: string };

export type WebhookEvent = { key: string; label: string; readPermission: string; recordType: string; recordRoute: string; canSubscribe: boolean };

export type DeliveryStatus = "pending" | "retrying" | "delivered" | "failed";

export type DeliveryAttempt = {
  number: number;
  startedAt: string;
  durationMs: number;
  statusCode: number | null;
  error: string | null;
  responseExcerpt: string;
};

export type Delivery = {
  id: string;
  eventId: string;
  eventType: string;
  eventLabel: string;
  subscriptionId: string;
  subscriptionName: string | null;
  deliveryStatus: DeliveryStatus;
  tryCount: number;
  responseCode: number | null;
  lastError: string | null;
  nextAttemptAt: string | null;
  deliveredAt: string | null;
  recordType: string;
  recordId: string;
  payload: unknown;
  attempts: DeliveryAttempt[];
  createdAt: string;
  replayOf: string | null;
  canReplay: boolean;
};

export const integrationsChanged = "erp:integrations-changed";
