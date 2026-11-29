import { beforeEach, describe, expect, it, vi } from "vitest";

const b64url = (o: unknown) => Buffer.from(JSON.stringify(o)).toString("base64url");

const mockCookie = (token: string | undefined) => {
  vi.doMock("next/headers", () => ({
    cookies: () => Promise.resolve({ get: () => (token === undefined ? undefined : { value: token }) }),
  }));
};

/** can() decodes the unverified `perm` claim from the session JWT (the API is the authority). */
describe("can() perm claim", () => {
  beforeEach(() => {
    vi.resetModules();
    vi.unstubAllGlobals();
  });

  it("finds a code in the perm array", async () => {
    mockCookie(`h.${b64url({ perm: ["pdm.material.read"] })}.s`);
    const { can } = await import("./perm");
    expect(await can("pdm.material.read")).toBe(true);
    expect(await can("iam.user.manage")).toBe(false);
  });

  it("is false without a token or a junk payload", async () => {
    mockCookie(undefined);
    const { can } = await import("./perm");
    expect(await can("org.read")).toBe(false);

    mockCookie("not-a-jwt");
    const { can: canJunk } = await import("./perm");
    expect(await canJunk("org.read")).toBe(false);
  });
});
