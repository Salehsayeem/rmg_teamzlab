import { describe, expect, it } from "vitest";
import { orderProblems } from "./orderValidation";

const MSGS = {
  code: "code",
  buyer: "buyer",
  buyerPo: "buyerPo",
  currency: "currency",
  orderDate: "orderDate",
  version: "version",
  price: "price",
  noQty: "noQty",
  qtyPositive: "qtyPositive",
  cellMismatch: "cellMismatch",
  scheduleHalf: "scheduleHalf",
};

const HEADER = { code: "ORD-1", buyerId: "b1", buyerPo: "PO-1", currency: "USD", orderDate: "2026-12-01" };
const VERSION = { id: "v1", cells: ["RED|S", "RED|M"] };

describe("orderProblems", () => {
  it("accepts a complete order against the variant matrix", () => {
    const problems = orderProblems(
      HEADER,
      [{ styleVersionId: "v1", price: "5", qtys: { "RED|S": "10", "RED|M": "20" }, schedules: [{ shipDate: "2027-01-15", qty: "30" }] }],
      [VERSION],
      MSGS,
    );
    expect(problems).toEqual([]);
  });

  it("flags missing header fields by scope", () => {
    const problems = orderProblems({ ...HEADER, code: "  ", currency: "US" }, [], [VERSION], MSGS);
    expect(problems.map((p) => p.scope).sort()).toEqual(["code", "currency"]);
  });

  it("flags a line whose version is not selected", () => {
    const problems = orderProblems(HEADER, [{ styleVersionId: "", price: "", qtys: {}, schedules: [] }], [VERSION], MSGS);
    expect(problems).toContainEqual({ scope: "line0", msg: "version" });
  });

  it("flags qty cells outside the variant matrix and non-positive quantities", () => {
    const problems = orderProblems(
      HEADER,
      [{ styleVersionId: "v1", price: "5", qtys: { "BLUE|S": "10", "RED|S": "0" }, schedules: [] }],
      [VERSION],
      MSGS,
    );
    expect(problems.some((p) => p.msg.includes("cellMismatch"))).toBe(true);
    expect(problems.some((p) => p.msg.includes("qtyPositive"))).toBe(true);
  });

  it("flags a half-filled schedule row and an empty quantity set", () => {
    const problems = orderProblems(
      HEADER,
      [{ styleVersionId: "v1", price: "5", qtys: {}, schedules: [{ shipDate: "2027-01-15", qty: "" }] }],
      [VERSION],
      MSGS,
    );
    expect(problems).toContainEqual({ scope: "line0", msg: "noQty" });
    expect(problems).toContainEqual({ scope: "line0", msg: "scheduleHalf" });
  });
});
