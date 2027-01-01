import { describe, expect, it } from "vitest";
import { verifyOutcome, verifyView } from "./verify";

/** The screen's copy as the page passes it in (en wording): the view picks by key, never
 *  by wording of its own. */
const copy = {
  verifiedTitle: "Email verified",
  verifiedBody: "Your email address is confirmed. You can close this page.",
  invalidTitle: "This verification link is invalid",
  invalidBody:
    "The link may have expired or was already used. Sign in and resend the verification link from your account page.",
  transientTitle: "Verification did not go through",
  transientBody:
    "Could not check the link just now — the verification service is not answering. Try again in a minute.",
  retry: "Try again",
  signIn: "Sign in",
};

/** The verify screen's state from the API's answer: an unusable link and a service
 *  that did not answer must not read the same — the second one is worth a retry. */
describe("verifyOutcome", () => {
  it("a 2xx answer means the email is verified", () => {
    expect(verifyOutcome({ ok: true, status: 200 })).toBe("verified");
  });

  it("422 is the API's TOKEN_INVALID (unknown, expired or used) — the link is spent", () => {
    expect(verifyOutcome({ ok: false, status: 422 })).toBe("invalid");
  });

  it("rate limiting is transient — the link was never looked at", () => {
    expect(verifyOutcome({ ok: false, status: 429 })).toBe("transient");
  });

  it("no answer at all (API down, network failure) is transient", () => {
    expect(verifyOutcome(null)).toBe("transient");
  });

  it("server-side failures and unexpected statuses never blame the link", () => {
    for (const status of [400, 401, 403, 404, 408, 500, 502, 503, 504]) {
      expect(verifyOutcome({ ok: false, status }), `status ${status}`).toBe("transient");
    }
  });
});

/** The transient state must read as its own thing on the screen: the page's server
 *  component cannot be imported under vitest (path alias), so what it shows — title,
 *  body, links — is decided here and pinned. */
describe("verifyView", () => {
  it("transient: its own title and body, the same link again, and the way out", () => {
    expect(verifyView("transient", copy, "abc123", "en")).toEqual({
      tone: "error",
      title: copy.transientTitle,
      body: copy.transientBody,
      retryHref: "/en/verify?token=abc123",
      showSignIn: true,
    });
  });

  it("the retry keeps the token exactly — encoded, in the page's own locale", () => {
    expect(verifyView("transient", copy, "a b&c", "bn").retryHref).toBe("/bn/verify?token=a%20b%26c");
  });

  it("invalid: the spent-link copy, and nothing to retry", () => {
    expect(verifyView("invalid", copy, "abc123", "en")).toEqual({
      tone: null,
      title: copy.invalidTitle,
      body: copy.invalidBody,
      retryHref: null,
      showSignIn: true,
    });
  });

  it("verified: a settled state with no retry and no sign-in", () => {
    expect(verifyView("verified", copy, "abc123", "en")).toEqual({
      tone: "success",
      title: copy.verifiedTitle,
      body: copy.verifiedBody,
      retryHref: null,
      showSignIn: false,
    });
  });

  it("a real 429 and a dead network land on the same retryable view, never the invalid one", () => {
    const byStatus = verifyView(verifyOutcome({ ok: false, status: 429 }), copy, "abc123", "en");
    const byNetwork = verifyView(verifyOutcome(null), copy, "abc123", "en");
    expect(byStatus).toEqual(byNetwork);
    expect(byStatus.title).not.toContain("invalid");
  });
});
