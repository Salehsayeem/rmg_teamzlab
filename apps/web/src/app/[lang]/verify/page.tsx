import { Suspense } from "react";
import Link from "next/link";
import { notFound, redirect } from "next/navigation";
import { API_URL } from "@/lib/api";
import { getDict, isLang } from "@/lib/i18n/getDict";
import { verifyOutcome, verifyView, type VerifyOutcome } from "@/lib/verify";

/**
 * Public email-verification screen (spec 2026-12-08): the ?token= link from signup/invite/
 * account resend. Server-side so the outcome renders in the HTML (route check + no client
 * fetch flash); the verify call is one-time. On success the page redirects to ?verified=1 —
 * a token-less URL — so the one-time token leaves the address bar: a bookmark, a refresh or
 * a shared URL can no longer replay it into the "invalid" panel. Without a token nothing is
 * called. A rate-limited (429) or unanswered call is NOT "invalid or expired" — the link may
 * still be good — so it renders its own state and offers a retry (lib/verify).
 * searchParams are runtime data under cacheComponents — the await sits inside Suspense
 * (same pattern as the account page's cookie read).
 */
export default function VerifyPage({
  params,
  searchParams,
}: {
  params: Promise<{ lang: string }>;
  searchParams: Promise<{ token?: string; verified?: string }>;
}) {
  return (
    <Suspense fallback={<div className="min-h-screen" />}>
      <VerifyInner params={params} searchParams={searchParams} />
    </Suspense>
  );
}

async function VerifyInner({
  params,
  searchParams,
}: {
  params: Promise<{ lang: string }>;
  searchParams: Promise<{ token?: string; verified?: string }>;
}) {
  const { lang } = await params;
  if (!isLang(lang)) notFound();
  const dict = getDict(lang);
  const t = dict.verify;

  const { token, verified } = await searchParams;
  // ?verified=1 is where the success redirect lands: a settled state, nothing to call.
  let outcome: VerifyOutcome = verified === "1" ? "verified" : "invalid";
  if (token) {
    let res: Response | null = null;
    try {
      res = await fetch(`${API_URL}/iam/verify`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ token }),
        cache: "no-store",
      });
    } catch {
      res = null; // no answer at all — transient, the link is not to blame
    }
    outcome = verifyOutcome(res);
    // redirect() unwinds via a thrown sentinel: it sits outside the try on purpose.
    if (outcome === "verified") redirect(`/${lang}/verify?verified=1`);
  }

  // What the screen says per outcome is decided and unit-tested in lib/verify.
  const view = verifyView(outcome, t, token, lang);
  // text-foreground, not text-primary: #5d87ff is 3.29:1 on white. The underline drops on
  // hover, as on the app's other foreground links — no brand tint under the pointer either.
  const link = "font-medium text-foreground underline underline-offset-2 hover:no-underline";

  return (
    <div className="flex min-h-screen items-center justify-center p-6">
      <div className="w-full max-w-[400px]">
        <div className="flex items-center gap-2.5 px-2 pb-6">
          <span
            aria-hidden="true"
            className="flex size-9 items-center justify-center rounded-lg bg-primary text-sm font-semibold text-primary-foreground"
          >
            {dict.app.mark}
          </span>
          <span className="text-base font-semibold tracking-tight">{dict.app.name}</span>
        </div>
        <div
          role="status"
          className={`rounded-lg border border-border bg-card p-6 ${view.tone === "success" ? "bg-lightsuccess" : view.tone === "error" ? "bg-lighterror" : ""}`}
        >
          <h1 className="text-xl font-semibold tracking-tight">{view.title}</h1>
          <p className="mt-1 text-sm text-sidebar-foreground">{view.body}</p>
          {/* The token is not spent on a transient answer: the same link is worth another try. */}
          {view.retryHref && (
            <p className="mt-4 text-sm text-sidebar-foreground">
              <Link href={view.retryHref} className={link}>
                {t.retry}
              </Link>
            </p>
          )}
          {view.showSignIn && (
            <p className="mt-4 text-sm text-sidebar-foreground">
              <Link href={`/${lang}/login`} className={link}>
                {t.signIn}
              </Link>
            </p>
          )}
        </div>
      </div>
    </div>
  );
}
