import { describe, expect, it } from "vitest";
import { kindHref, kindLabelKey, SEARCH_KINDS } from "./search";

const ID = "3f2a9c1e-7b4d-4e6a-9f10-1c2d3e4f5a6b";

describe("kindHref", () => {
  it("routes every wire kind to the screen that owns the record", () => {
    expect(kindHref("buyers", ID)).toBe(`/buyers/${ID}`);
    expect(kindHref("orders", ID)).toBe(`/orders/${ID}`);
    expect(kindHref("styles", ID)).toBe(`/styles/${ID}`);
    expect(kindHref("materials", ID)).toBe(`/materials/${ID}/edit`);
    expect(kindHref("costing", ID)).toBe(`/costing/${ID}`);
    expect(kindHref("sampling", ID)).toBe(`/sampling/${ID}`);
    expect(kindHref("production", ID)).toBe(`/production/${ID}`);
    expect(kindHref("shipment", ID)).toBe(`/shipment/${ID}`);
    expect(kindHref("facilities", ID)).toBe(`/facilities/${ID}`);
    // Users have no detail page — the hit opens the list.
    expect(kindHref("users", "anything")).toBe("/users");
  });

  it("refuses an unknown kind or a malformed id instead of building a broken link", () => {
    expect(kindHref("invoices", ID)).toBeNull();
    expect(kindHref("orders", "../../iam/users")).toBeNull();
    expect(kindHref("orders", "")).toBeNull();
  });
});

describe("kindLabelKey", () => {
  it("maps only the kinds this app knows", () => {
    for (const kind of SEARCH_KINDS) expect(kindLabelKey(kind)).toBe(kind);
    expect(kindLabelKey("invoices")).toBeNull();
  });
});
