import { describe, expect, it } from "vitest";
import { claimOverlay, isTopmost, releaseOverlay } from "./dialogKeys";

describe("dialogKeys overlay coordination", () => {
  it("topmost follows claim order; release restores the previous topmost", () => {
    const a = claimOverlay();
    expect(isTopmost(a)).toBe(true);
    const b = claimOverlay();
    expect(isTopmost(a)).toBe(false);
    expect(isTopmost(b)).toBe(true);
    releaseOverlay(b);
    expect(isTopmost(a)).toBe(true);
    releaseOverlay(a);
    expect(isTopmost(a)).toBe(false);
  });

  it("releasing an unknown id is a no-op", () => {
    expect(() => releaseOverlay(Symbol("unknown"))).not.toThrow();
  });
});
