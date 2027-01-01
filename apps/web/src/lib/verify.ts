/** What the verify screen shows after one attempt with a token. */
export type VerifyOutcome = "verified" | "transient" | "invalid";

/**
 * Maps the verify call's answer to the screen's state.
 *  - 2xx: the email is verified.
 *  - 422: the API's TOKEN_INVALID (unknown, expired or already used) — the link is spent.
 *  - anything else, or no answer at all: TRANSIENT. A rate-limited call (429), an API
 *    that is down or a network failure says nothing about the link, which was either
 *    never looked at or may still be good — telling the user "invalid or expired" here
 *    sent valid links to the bin.
 */
export function verifyOutcome(res: Pick<Response, "ok" | "status"> | null): VerifyOutcome {
  if (res?.ok) return "verified";
  if (res?.status === 422) return "invalid";
  return "transient";
}

/** What the verify screen renders for an outcome. */
export type VerifyView = {
  title: string;
  body: string;
  /** success (settled) or error (worth a retry); null for the plain invalid panel. */
  tone: "success" | "error" | null;
  /** Transient only: the same link again — the token was not spent. */
  retryHref: string | null;
  /** Every unsettled state offers the way back in. */
  showSignIn: boolean;
};

/** The screen's copy, by key (the dictionary's `verify` section). */
export type VerifyCopy = {
  verifiedTitle: string;
  verifiedBody: string;
  invalidTitle: string;
  invalidBody: string;
  transientTitle: string;
  transientBody: string;
};

/**
 * The screen for an outcome. The transient state is a screen of its own — its own words,
 * the same link to try again, and never the "invalid" panel — and nothing here decides
 * by wording, so a dictionary change cannot blur the two.
 */
export function verifyView(
  outcome: VerifyOutcome,
  t: VerifyCopy,
  token: string | undefined,
  lang: string,
): VerifyView {
  if (outcome === "verified") {
    return { tone: "success", title: t.verifiedTitle, body: t.verifiedBody, retryHref: null, showSignIn: false };
  }
  if (outcome === "transient") {
    return {
      tone: "error",
      title: t.transientTitle,
      body: t.transientBody,
      retryHref: `/${lang}/verify?token=${encodeURIComponent(token ?? "")}`,
      showSignIn: true,
    };
  }
  return { tone: null, title: t.invalidTitle, body: t.invalidBody, retryHref: null, showSignIn: true };
}
