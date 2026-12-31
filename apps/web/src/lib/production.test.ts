import { describe, expect, it } from "vitest";
import { requiredTotalsByUom } from "./production";

type Total = { uomCode: string; requiredQty: number };

const totalFor = (totals: Total[], uomCode: string) =>
  totals.find((total) => total.uomCode === uomCode)?.requiredQty;

describe("requiredTotalsByUom", () => {
  it("sums a single-UOM list into one total", () => {
    const totals = requiredTotalsByUom([
      { uomCode: "KG", requiredQty: 4838.4 },
      { uomCode: "KG", requiredQty: 302.4 },
    ]);
    expect(totals).toHaveLength(1);
    expect(totals[0].uomCode).toBe("KG");
    expect(totals[0].requiredQty).toBeCloseTo(5140.8, 10);
  });

  it("keeps one figure per UOM — kilograms and pieces never add up", () => {
    const totals = requiredTotalsByUom([
      { uomCode: "KG", requiredQty: 4838.4 },
      { uomCode: "PC", requiredQty: 172800 },
      { uomCode: "KG", requiredQty: 302.4 },
    ]);
    expect(totals.map((total) => total.uomCode)).toEqual(["KG", "PC"]); // first-appearance order
    expect(totalFor(totals, "KG")).toBeCloseTo(5140.8, 10);
    expect(totalFor(totals, "PC")).toBe(172800);
  });

  it("answers an empty list with no totals", () => {
    expect(requiredTotalsByUom([])).toEqual([]);
  });
});
