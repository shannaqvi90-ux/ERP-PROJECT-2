import { describe, expect, it } from "vitest";
import { byteSize } from "./bytes";

describe("byte sizes on the platform screens", () => {
  it("reads small use in a unit that shows it, never 0.00 GB (critic p17 round 2: 11,181 bytes shown as 0.00 GB)", () => {
    expect(byteSize(11181)).toEqual({ value: "11", unit: "kb" });
    expect(byteSize(9 * 1024 + 1000)).toEqual({ value: "10", unit: "kb" });
    expect(byteSize(0)).toEqual({ value: "0", unit: "b" });
    expect(byteSize(1023)).toEqual({ value: "1023", unit: "b" });
    expect(byteSize(1024)).toEqual({ value: "1", unit: "kb" });
    expect(byteSize(5 * 1024 * 1024 + 512 * 1024)).toEqual({ value: "5.5", unit: "mb" });
    expect(byteSize(53687091200)).toEqual({ value: "50", unit: "gb" });
    expect(byteSize(1073741824)).toEqual({ value: "1", unit: "gb" });
  });
});
