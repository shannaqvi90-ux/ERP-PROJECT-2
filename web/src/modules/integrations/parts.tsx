import { useI18n } from "../../kernel/i18n";
import type { DeliveryStatus, TokenState } from "./types";

/** A moment in the screen's language and numerals. */
export function DateTime({ value }: { value: string | null | undefined }) {
  const { format } = useI18n();
  return <>{value ? format.dateTime(value) : ""}</>;
}

/** The word for where an API token stands. */
export function StateBadge({ state }: { state: TokenState }) {
  const { t } = useI18n();
  return <span className={`ig-badge ig-${state}`}>{t(`integrations.token.state.${state}`)}</span>;
}

/** The word for where a webhook delivery stands. */
export function DeliveryBadge({ status }: { status: DeliveryStatus }) {
  const { t } = useI18n();
  return <span className={`ig-badge ig-${status}`}>{t(`integrations.delivery.status.${status}`)}</span>;
}
