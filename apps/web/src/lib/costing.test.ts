import { describe, expect, it } from "vitest";
import { costingTotals } from "./costing";

describe("costingTotals", () => {
  it("computes the pinned demo sheet: direct 4.435 with 8% overhead / 5% commission", () => {
    const totals = costingTotals([1.512, 0.063, 0.6, 2.16, 0.1], 8, 5, 6.5);
    expect(totals.directCost).toBeCloseTo(4.435, 12);
    expect(totals.overheadAmount).toBeCloseTo(0.3548, 12);
    expect(totals.commissionAmount).toBeCloseTo(0.22175, 12);
    expect(totals.totalCost).toBeCloseTo(5.01155, 12);
    expect(totals.quotedPrice).toBe(6.5);
    expect(totals.marginAmount).toBeCloseTo(1.48845, 12);
    expect(totals.marginPct).toBeCloseTo(22.899230769230776, 10);
  });

  it("returns a null marginPct for a zero quote — a percentage of zero is undefined", () => {
    const totals = costingTotals([2, 3], 10, 0, 0);
    expect(totals.totalCost).toBeCloseTo(5.5, 12);
    expect(totals.marginAmount).toBeCloseTo(-5.5, 12);
    expect(totals.marginPct).toBeNull();
  });

  it("returns a null marginPct for a negative quote — the server only prices a positive quote", () => {
    const totals = costingTotals([2, 3], 10, 0, -5);
    expect(totals.marginAmount).toBeCloseTo(-10.5, 12);
    expect(totals.marginPct).toBeNull();
  });

  it("handles empty lines: zero costs, the quote itself as margin", () => {
    const totals = costingTotals([], 10, 3, 100);
    expect(totals.directCost).toBe(0);
    expect(totals.overheadAmount).toBe(0);
    expect(totals.commissionAmount).toBe(0);
    expect(totals.totalCost).toBe(0);
    expect(totals.marginAmount).toBe(100);
    expect(totals.marginPct).toBe(100);
  });

  it("lands margin 0 / marginPct 0 when the quote sits exactly on the total", () => {
    const totals = costingTotals([4.435], 10, 3, 5.01155);
    expect(totals.marginAmount).toBeCloseTo(0, 12);
    expect(totals.marginPct).toBeCloseTo(0, 10);
  });
});
