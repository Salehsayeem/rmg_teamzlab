import { describe, expect, it } from "vitest";
import { filterOptions, nextActive } from "./combobox";

const UOMS = [
  { id: "PC", label: "Piece (PC)" },
  { id: "KG", label: "Kilogram (KG)" },
  { id: "M", label: "Meter (M)" },
  { id: "YD", label: "Yard (YD)" },
  { id: "M2", label: "Square Meter (M2)" },
  { id: "DOZ", label: "Dozen (DOZ)" },
];

describe("filterOptions", () => {
  it("filters case-insensitively on the label", () => {
    expect(filterOptions(UOMS, "piec")).toEqual([{ id: "PC", label: "Piece (PC)" }]);
    expect(filterOptions(UOMS, "SQUARE")).toEqual([{ id: "M2", label: "Square Meter (M2)" }]);
  });

  it("matches anywhere in the label", () => {
    expect(filterOptions(UOMS, "(KG)")).toEqual([{ id: "KG", label: "Kilogram (KG)" }]);
  });

  it("returns everything for an empty or whitespace query, order preserved", () => {
    expect(filterOptions(UOMS, "")).toEqual(UOMS);
    expect(filterOptions(UOMS, "   ")).toEqual(UOMS);
  });

  it("returns nothing when no label matches", () => {
    expect(filterOptions(UOMS, "zzz")).toEqual([]);
  });
});

describe("nextActive", () => {
  it("opens downward onto the first option from no selection", () => {
    expect(nextActive(-1, 6, "ArrowDown")).toBe(0);
  });

  it("opens upward onto the last option from no selection", () => {
    expect(nextActive(-1, 6, "ArrowUp")).toBe(5);
  });

  it("wraps at both ends", () => {
    expect(nextActive(5, 6, "ArrowDown")).toBe(0);
    expect(nextActive(0, 6, "ArrowUp")).toBe(5);
  });

  it("moves and jumps", () => {
    expect(nextActive(2, 6, "ArrowDown")).toBe(3);
    expect(nextActive(2, 6, "ArrowUp")).toBe(1);
    expect(nextActive(2, 6, "Home")).toBe(0);
    expect(nextActive(2, 6, "End")).toBe(5);
  });

  it("stays at none for an empty list", () => {
    expect(nextActive(-1, 0, "ArrowDown")).toBe(-1);
  });
});
