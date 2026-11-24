import { RequestsScreen } from "./RequestsPage";

/** Waiting for my approval: the requests that wait for the caller (or for someone they stand in for), the longest waiting first. */
export function InboxPage() {
  return <RequestsScreen inbox />;
}

/** Every approval request of the workspace. */
export function RequestsPage() {
  return <RequestsScreen inbox={false} />;
}
