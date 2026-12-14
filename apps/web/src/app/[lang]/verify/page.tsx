import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { API_URL } from "@/lib/api";
import { getDict, isLang } from "@/lib/i18n/getDict";

/**
 * Public email-verification screen (spec 2026-12-08): the ?token= link from signup/invite/
 * account resend. Server-side so the verified/invalid state renders in the HTML (route
 * check + no client fetch flash); the verify call is one-time, so a refresh after success
 * re-answers TOKEN_INVALID and lands on the invalid panel with the resend guidance.
 * searchParams are runtime data under cacheComponents — the await sits inside Suspense
 * (same pattern as the account page's cookie read).
 */
export default function VerifyPage({
  params,
  searchParams,
}: {
  params: Promise<{ lang: string }>;
  searchParams: Promise<{ token?: string }>;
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
  searchParams: Promise<{ token?: string }>;
}) {
  const { lang } = await params;
  if (!isLang(lang)) notFound();
  const dict = getDict(lang);
  const t = dict.verify;

  const { token } = await searchParams;
  let verified = false;
  if (token) {
    try {
      const res = await fetch(`${API_URL}/iam/verify`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ token }),
        cache: "no-store",
      });
      verified = res.ok;
    } catch {
      verified = false;
    }
  }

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
          className={`rounded-lg border border-border bg-card p-6 ${verified ? "bg-lightsuccess" : ""}`}
        >
          <h1 className="text-xl font-semibold tracking-tight">
            {verified ? t.verifiedTitle : t.invalidTitle}
          </h1>
          <p className="mt-1 text-sm text-sidebar-foreground">
            {verified ? t.verifiedBody : t.invalidBody}
          </p>
          {!verified && (
            <p className="mt-4 text-sm text-sidebar-foreground">
              <Link
                href={`/${lang}/login`}
                className="font-medium text-foreground underline underline-offset-2 hover:text-primary"
              >
                {t.signIn}
              </Link>
            </p>
          )}
        </div>
      </div>
    </div>
  );
}
