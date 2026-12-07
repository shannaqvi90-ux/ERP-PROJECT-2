import type { Language } from "./format";
import { translate } from "./i18n";
import { toast } from "./ui";

/**
 * Helpers for record actions that a module registers for the command palette (extensions
 * `recordActions`) and that are done at once with the record found, without opening it: copy one of
 * its values, write it an e-mail, call it.
 */

/** Copies a value of the record and says so (a toast in the screen's language). */
export async function copyValue(value: string, language: Language): Promise<void> {
  try {
    await navigator.clipboard.writeText(value);
    toast(translate(language, "shell.palette.record.copied", { value }), "success");
  } catch {
    toast(translate(language, "shell.palette.record.copyFailed"), "error");
  }
}

/** Opens an address the browser hands to another program: mailto: for e-mail, tel: for a call. */
export function openExternal(address: string): void {
  if (!/^(mailto|tel):/.test(address)) throw new Error(`Not an e-mail or telephone address: ${address}`);
  // The browser hands it to the mail or phone program; the page stays as it is.
  window.open(address, "_self");
}

/** A telephone number as a tel: address (digits and a leading +; spaces and dashes dropped). */
export function telAddress(number: string): string {
  const digits = number.replace(/[^\d+]/g, "");
  return `tel:${digits.startsWith("+") ? "+" + digits.slice(1).replace(/\+/g, "") : digits.replace(/\+/g, "")}`;
}
