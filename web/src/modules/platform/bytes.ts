/** A size unit of the platform screens: bytes, KB, MB, GB or TB (binary, as the plans' limits are set). */
export type ByteUnit = "b" | "kb" | "mb" | "gb" | "tb";

/**
 * Bytes as a person reads them: the largest unit that keeps the number at 1 or more, rounded to one decimal below 10 and to a whole number from 10
 * up, as a decimal string made with whole-number arithmetic (no floating point): 11,181 bytes is "10.9" KB, never "0.00" GB.
 */
export function byteSize(bytes: number): { value: string; unit: ByteUnit } {
  const units = ["b", "kb", "mb", "gb", "tb"] as const satisfies readonly ByteUnit[];
  const whole = BigInt(Math.max(0, Math.round(bytes)));
  let unit = 0;
  let divisor = 1n;
  while (unit < units.length - 1 && whole >= divisor * 1024n) {
    divisor *= 1024n;
    unit++;
  }
  if (unit === 0) return { value: whole.toString(), unit: "b" };
  // Rounded to the nearest tenth (below 10) or whole unit (from 10 up).
  const tenths = (whole * 20n + divisor) / (2n * divisor);
  if (tenths < 100n) {
    const decimal = tenths % 10n;
    return { value: decimal === 0n ? `${tenths / 10n}` : `${tenths / 10n}.${decimal}`, unit: units[unit] ?? "tb" };
  }
  return { value: `${(whole * 2n + divisor) / (2n * divisor)}`, unit: units[unit] ?? "tb" };
}
