import { describe, expect, it } from "vitest";
import { isGuid } from "./guid";

/** Server-action arguments reach the API path by string interpolation — only a
 *  well-formed id may be built into a URL. */
describe("isGuid", () => {
  it("accepts a canonical 8-4-4-4-12 hex id in either case", () => {
    expect(isGuid("3f2504e0-4f89-41d3-9a0c-0305e82c3301")).toBe(true);
    expect(isGuid("3F2504E0-4F89-41D3-9A0C-0305E82C3301")).toBe(true);
    expect(isGuid("00000000-0000-0000-0000-000000000000")).toBe(true);
  });

  it("rejects anything a path could be twisted with", () => {
    expect(isGuid("")).toBe(false);
    expect(isGuid("3f2504e0-4f89-41d3-9a0c")).toBe(false);
    expect(isGuid("../../users")).toBe(false);
    expect(isGuid("abc/../../status")).toBe(false);
    expect(isGuid("3f2504e0-4f89-41d3-9a0c-0305e82c3301/revoke")).toBe(false);
    expect(isGuid("{3f2504e0-4f89-41d3-9a0c-0305e82c3301}")).toBe(false);
    expect(isGuid("3f2504e0-4f89-41d3-9a0c-0305e82c330g")).toBe(false);
    expect(isGuid(" 3f2504e0-4f89-41d3-9a0c-0305e82c3301")).toBe(false);
    expect(isGuid("3f2504e04f8941d39a0c0305e82c3301")).toBe(false);
  });
});
