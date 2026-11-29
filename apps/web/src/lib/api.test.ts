import { beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError, apiFetch } from "./api";

const ok = (payload: unknown) =>
  new Response(JSON.stringify(payload), { status: 200, headers: { "Content-Type": "application/json" } });

vi.mock("next/headers", () => ({
  cookies: () => Promise.resolve({ get: () => ({ value: "tok" }) }),
}));

describe("apiFetch envelope handling", () => {
  beforeEach(() => vi.unstubAllGlobals());

  it("unwraps the {data, meta} envelope", async () => {
    vi.stubGlobal("fetch", vi.fn(async () => ok({ data: [1, 2, 3], meta: { nextCursor: "abc" } })));
    const { data, meta } = await apiFetch<number[]>("/x");
    expect(data).toEqual([1, 2, 3]);
    expect(meta.nextCursor).toBe("abc");
  });

  it("forwards the session cookie as bearer", async () => {
    const fetchMock = vi.fn(async (_url: string | URL, init?: RequestInit) => ok({ data: null, meta: null }));
    vi.stubGlobal("fetch", fetchMock);
    await apiFetch("/x");
    const headers = (fetchMock.mock.calls[0]?.[1]?.headers ?? {}) as Record<string, string>;
    expect(headers.Authorization).toBe("Bearer tok");
  });

  it("throws ApiError from array-shaped problem+json", async () => {
    const problem = { code: "X", errors: ["a", "b"] };
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => new Response(JSON.stringify(problem), { status: 422 })),
    );
    const err = (await apiFetch("/x").catch((e) => e)) as ApiError;
    expect(err).toBeInstanceOf(ApiError);
    expect(err.status).toBe(422);
    expect(err.code).toBe("X");
    expect(err.errors).toEqual(["a", "b"]);
  });

  it("maps dict-shaped problem+json onto fieldErrors", async () => {
    const problem = { code: "VALIDATION_FAILED", errors: { code: ["taken"] } };
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => new Response(JSON.stringify(problem), { status: 422 })),
    );
    const err = (await apiFetch("/x").catch((e) => e)) as ApiError;
    expect(err.fieldErrors).toEqual({ code: ["taken"] });
  });
});
