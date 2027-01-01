import { describe, expect, it } from "vitest";
import {
  costingTotals,
  formatLineMoney,
  formatMoney,
  formatPct,
  formatQty,
  formatTotalMoney,
  lineAmount,
} from "./costing";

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

// Display precision vs the quote-floor guard: approve compares EXACT decimals
// (quoted ≥ total), so a total of 5.01155 shown as "USD 5.01" sat next to a rejected
// quote of 5.01. Line values are stored at 4 dp, computed totals at up to 6 dp — the
// formatters below never round those away.
describe("money formatting", () => {
  it("formatMoney keeps sheet-level money at 2 dp with an explicit currency", () => {
    expect(formatMoney(6.5, "USD")).toBe("USD 6.50");
    expect(formatMoney(1234567.891, "BDT")).toBe("BDT 1,234,567.89");
    expect(formatMoney(4.435)).toBe("4.44");
  });

  it("line rate and amount keep the stored 4-dp precision, trailing zeros trimmed", () => {
    // The demo sheet's lines: consumption × rate carries 3–4 decimals.
    expect(formatLineMoney(1.512, "USD")).toBe("USD 1.512");
    expect(formatLineMoney(0.063, "USD")).toBe("USD 0.063");
    expect(formatLineMoney(2.16, "USD")).toBe("USD 2.16");
    expect(formatLineMoney(0.6, "USD")).toBe("USD 0.6");
    expect(formatLineMoney(4.5)).toBe("4.5");
    expect(formatLineMoney(1234.5, "USD")).toBe("USD 1,234.5");
  });

  it("computed totals are exact (4-dp amounts × 2-dp percentages → up to 6 dp)", () => {
    const totals = costingTotals([1.512, 0.063, 0.6, 2.16, 0.1], 8, 5, 6.5);
    expect(formatTotalMoney(totals.directCost, "USD")).toBe("USD 4.435");
    expect(formatTotalMoney(totals.overheadAmount, "USD")).toBe("USD 0.3548");
    expect(formatTotalMoney(totals.commissionAmount, "USD")).toBe("USD 0.22175");
    expect(formatTotalMoney(totals.totalCost, "USD")).toBe("USD 5.01155");
    expect(formatTotalMoney(totals.marginAmount, "USD")).toBe("USD 1.48845");
    // Trimmed: a whole or short decimal never grows padding zeros.
    expect(formatTotalMoney(3.075, "USD")).toBe("USD 3.075");
    expect(formatTotalMoney(7, "USD")).toBe("USD 7");
  });

  it("a total never displays as the 2-dp quote it beats", () => {
    // 5.01 is rejected (below 5.01155): the exact total must not read "5.01".
    expect(formatTotalMoney(5.01155)).not.toBe(formatMoney(5.01));
    expect(formatTotalMoney(5.01155)).toBe("5.01155");
  });

  it("never prints a negative zero", () => {
    // A margin of −0.00155 rounds to zero at 2 dp: "USD -0.00" read as corruption.
    expect(formatMoney(5.01 - 5.01155, "USD")).toBe("USD 0.00");
    expect(formatMoney(-0)).toBe("0.00");
    expect(formatMoney(-(0.1 + 0.2 - 0.3))).toBe("0.00"); // float noise
    expect(formatLineMoney(-0.00001)).toBe("0");
    expect(formatTotalMoney(-1e-12)).toBe("0");
    expect(formatTotalMoney(-0)).toBe("0");
    expect(formatPct(-0.000001)).toBe("0.00");
    expect(formatPct(-0)).toBe("0.00");
    expect(formatQty(-0)).toBe("0");
  });

  it("a real negative keeps its sign", () => {
    expect(formatMoney(-5.5, "USD")).toBe("USD -5.50");
    expect(formatTotalMoney(-0.00155, "USD")).toBe("USD -0.00155");
    expect(formatLineMoney(-1.512, "USD")).toBe("USD -1.512");
    expect(formatPct(-22.899)).toBe("-22.90");
  });

  it("percentages and quantities", () => {
    expect(formatPct(8)).toBe("8.00");
    expect(formatPct(22.899230769230776)).toBe("22.90");
    expect(formatQty(0.336)).toBe("0.336");
    expect(formatQty(12)).toBe("12");
    expect(formatQty(12.5)).toBe("12.5");
  });
});

// The form's live preview must land on the same numbers the server stores: a line
// amount is written to numeric(18,4), so the unrounded product is not what the sheet holds.
describe("lineAmount", () => {
  it("rounds the product onto the stored 4-dp precision", () => {
    expect(lineAmount(0.35, 4.5)).toBe(1.575);
    expect(lineAmount(12.5, 0.12)).toBe(1.5);
    expect(lineAmount(0.336, 4.5)).toBe(1.512);
    expect(lineAmount(1.2345, 1.2345)).toBe(1.524); // 1.52399025
  });

  it("kills float noise in the product", () => {
    expect(lineAmount(0.1, 3)).toBe(0.3); // 0.30000000000000004
    expect(lineAmount(4.435, 1)).toBe(4.435);
  });

  it("mirrors the totals the server computes for the journey's sheet", () => {
    const amounts = [lineAmount(0.35, 4.5), lineAmount(12.5, 0.12)];
    const totals = costingTotals(amounts, 8, 5, 6.5);
    expect(formatTotalMoney(totals.directCost, "USD")).toBe("USD 3.075");
    expect(formatTotalMoney(totals.overheadAmount, "USD")).toBe("USD 0.246");
    expect(formatTotalMoney(totals.commissionAmount, "USD")).toBe("USD 0.15375");
    expect(formatTotalMoney(totals.totalCost, "USD")).toBe("USD 3.47475");
    expect(formatTotalMoney(totals.marginAmount, "USD")).toBe("USD 3.02525");
  });
});
