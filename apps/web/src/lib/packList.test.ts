import { describe, expect, it } from "vitest";
import {
  isBlankRow,
  packKey,
  packPayload,
  packProblems,
  payloadIndexes,
  rowQty,
  totalCartons,
  totalUnits,
  wholePositive,
  type PackRow,
} from "./packList";

const MSGS = { option: "option", duplicate: "duplicate", cartons: "cartons", units: "units" };

// The editor's choices: the ordered sizes of the shipment's customer order.
const OPTIONS = [
  { orderLineId: "l1", colorCode: "NAVY", sizeCode: "M" },
  { orderLineId: "l1", colorCode: "NAVY", sizeCode: "L" },
  { orderLineId: "l2", colorCode: "RED", sizeCode: "S" },
];
const NAVY_M = "l1|NAVY|M";
const NAVY_L = "l1|NAVY|L";

const row = (key = "", cartons = "4", unitsPerCarton = "25"): PackRow => ({ key, cartons, unitsPerCarton });
/** A row nothing was entered into — the editor's fresh row. */
const blank = (): PackRow => ({ key: "", cartons: "", unitsPerCarton: "" });

describe("wholePositive", () => {
  it("accepts a positive whole number and trims around it", () => {
    expect(wholePositive("4")).toBe(4);
    expect(wholePositive(" 12 ")).toBe(12);
    expect(wholePositive("007")).toBe(7);
  });

  it("rejects zero, negatives, fractions, text and numbers past the API's integer range", () => {
    for (const text of ["", "0", "-1", "1.5", "abc", "1e3", "2147483648"]) {
      expect(wholePositive(text), text).toBeNull();
    }
  });
});

describe("packKey", () => {
  it("identifies one ordered size by order line, color and size together", () => {
    expect(packKey(OPTIONS[0])).toBe(NAVY_M);
    // The same color / size on another order line is another size.
    expect(packKey({ orderLineId: "l2", colorCode: "NAVY", sizeCode: "M" })).not.toBe(NAVY_M);
  });
});

describe("rowQty / isBlankRow / totalCartons", () => {
  it("derives the quantity as cartons × units per carton", () => {
    expect(rowQty(row(NAVY_M, "4", "25"))).toBe(100);
  });

  it("has no quantity while either field is not a valid number", () => {
    expect(rowQty(row(NAVY_M, "", "25"))).toBeNull();
    expect(rowQty(row(NAVY_M, "4", "1.5"))).toBeNull();
  });

  it("has no quantity when the product is too large to be shown exactly", () => {
    expect(rowQty(row(NAVY_M, "2147483647", "2147483647"))).toBeNull();
  });

  it("treats a row as blank only when nothing is entered in it", () => {
    expect(isBlankRow(row("", "", ""))).toBe(true);
    expect(isBlankRow(row("", "  ", " "))).toBe(true);
    expect(isBlankRow(row(NAVY_M, "", ""))).toBe(false);
    expect(isBlankRow(row("", "3", ""))).toBe(false);
  });

  it("totals the cartons entered so far, with invalid fields counting as zero", () => {
    expect(totalCartons([row(NAVY_M, "4", "25"), row(NAVY_L, "2", "10"), row(NAVY_L, "abc", "")])).toBe(6);
    expect(totalCartons([])).toBe(0);
  });

  it("totals the units entered so far, with rows without an exact quantity counting as zero", () => {
    expect(totalUnits([row(NAVY_M, "4", "25"), row(NAVY_L, "2", "10"), row("", "3", "")])).toBe(120);
    expect(totalUnits([])).toBe(0);
  });
});

describe("packProblems", () => {
  it("accepts a complete list", () => {
    expect(packProblems([row(NAVY_M, "4", "25"), row("l2|RED|S", "8", "10")], OPTIONS, MSGS)).toEqual([]);
  });

  it("never flags a blank row — it is not sent", () => {
    expect(packProblems([row(NAVY_M), blank()], OPTIONS, MSGS)).toEqual([]);
  });

  it("flags a row with numbers but no size — it is half-filled, not blank", () => {
    expect(packProblems([blank(), row("", "3", "")], OPTIONS, MSGS)).toEqual([
      { scope: "row1", field: "option", msg: "option" },
    ]);
  });

  it("flags a row whose size is not chosen", () => {
    expect(packProblems([row("", "4", "25")], OPTIONS, MSGS)).toEqual([{ scope: "row0", field: "option", msg: "option" }]);
  });

  it("flags a size that is not among the order's offered sizes", () => {
    const gone = "l9|BLACK|XL";
    expect(packProblems([row(gone)], OPTIONS, MSGS)).toEqual([{ scope: "row0", field: "option", msg: "option" }]);
  });

  it("flags the cartons and the units per carton separately, on their own rows", () => {
    expect(
      packProblems([row(NAVY_M, "0", "25"), row(NAVY_L, "2", "1.5"), row("l2|RED|S", "abc", "-1")], OPTIONS, MSGS),
    ).toEqual([
      { scope: "row0", field: "cartons", msg: "cartons" },
      { scope: "row1", field: "units", msg: "units" },
      { scope: "row2", field: "cartons", msg: "cartons" },
      { scope: "row2", field: "units", msg: "units" },
    ]);
  });

  it("flags only the later of two rows that pack the same size", () => {
    expect(packProblems([row(NAVY_M, "4", "25"), row(NAVY_L), row(NAVY_M, "1", "10")], OPTIONS, MSGS)).toEqual([
      { scope: "row2", field: "option", msg: "duplicate" },
    ]);
  });
});

describe("packPayload / payloadIndexes", () => {
  it("builds the wire rows in display order and leaves blank rows out", () => {
    const rows = [row(NAVY_M, "4", "25"), blank(), row("l2|RED|S", "2", "10"), blank()];

    expect(packPayload(rows, OPTIONS)).toEqual([
      { orderLineId: "l1", colorCode: "NAVY", sizeCode: "M", cartons: 4, unitsPerCarton: 25 },
      { orderLineId: "l2", colorCode: "RED", sizeCode: "S", cartons: 2, unitsPerCarton: 10 },
    ]);
  });

  it("still carries a half-filled row — the client mirror is what keeps it from ever leaving", () => {
    expect(packPayload([row("", "3", "")], OPTIONS)).toEqual([
      { orderLineId: "", colorCode: "", sizeCode: "", cartons: 3, unitsPerCarton: 0 },
    ]);
  });

  it("takes a row's order line, color and size from the chosen option, whatever the codes hold", () => {
    const piped = [{ orderLineId: "l3", colorCode: "RED|M", sizeCode: "S|L" }];

    expect(packPayload([row(packKey(piped[0]), "1", "5")], piped)).toEqual([
      { orderLineId: "l3", colorCode: "RED|M", sizeCode: "S|L", cartons: 1, unitsPerCarton: 5 },
    ]);
  });

  it("maps every displayed row to its place in the payload, so a server error finds its row", () => {
    const rows = [row(NAVY_M), blank(), row(NAVY_L), blank(), row("l2|RED|S")];

    expect(payloadIndexes(rows)).toEqual([0, null, 1, null, 2]);
  });

  it("sends an empty list when every row is blank — that is a deliberate clear", () => {
    expect(packPayload([blank(), blank()], OPTIONS)).toEqual([]);
  });
});
