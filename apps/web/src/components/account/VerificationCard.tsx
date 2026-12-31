"use client";

import { useActionState, useState } from "react";
import { AlertIcon } from "@/components/icons";
import { resendVerificationAction, type VerificationState } from "@/lib/actions/invites";
import type { Dict, Lang } from "@/lib/i18n/getDict";

const CONTROL =
  "h-10 w-full rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

const INITIAL: VerificationState = { status: "idle" };

/**
 * Email verification card: shows a verified badge when the status is known,
 * otherwise the self-service resend. The API's one-time verifyUrl renders once
 * in a copyable field; ALREADY_VERIFIED flips to the friendly verified state.
 */
export function VerificationCard({
  lang,
  dict,
  email,
  verified,
}: {
  lang: Lang;
  dict: Dict;
  email: string;
  /** Known-true from an admin-grade read; undefined when the caller may not read it. */
  verified?: boolean;
}) {
  const t = dict.account.verification;
  const [state, formAction, pending] = useActionState(resendVerificationAction.bind(null, lang), INITIAL);
  const [copyState, setCopyState] = useState<"idle" | "copied" | "failed">("idle");
  const already = state.status === "already" || verified === true;

  async function copyUrl() {
    try {
      await navigator.clipboard.writeText(state.verifyUrl ?? "");
      setCopyState("copied");
      setTimeout(() => setCopyState("idle"), 2000);
    } catch {
      // Clipboard refused — the link was NOT copied. It is shown once, so saying
      // "Copied" here would lose it; the field stays selectable by hand.
      setCopyState("failed");
    }
  }

  return (
    <section className="rounded-lg border border-border bg-card p-6">
      <h2 className="text-base font-semibold">{t.title}</h2>
      <p dir="auto" className="mt-1 text-xs text-sidebar-foreground">
        {email}
      </p>
      {already ? (
        <p
          role="status"
          className="mt-3 rounded-lg bg-lightsuccess p-4 text-sm font-medium text-success"
        >
          {t.alreadyVerified}
        </p>
      ) : state.status === "sent" && state.verifyUrl ? (
        // A live region: the link line and a refused copy are both announced as they appear.
        <div role="status" className="mt-3">
          <p className="text-sm">{t.linkSent}</p>
          <div className="mt-2 flex gap-2">
            <input
              readOnly
              value={state.verifyUrl}
              aria-label={t.linkSent}
              dir="ltr"
              className={`${CONTROL} font-mono text-xs`}
            />
            <button
              type="button"
              onClick={copyUrl}
              className="h-10 shrink-0 rounded-lg border border-border px-4 text-sm font-medium transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
            >
              {copyState === "copied" ? t.copied : t.copy}
            </button>
          </div>
          {copyState === "failed" && (
            // A line under the link, not the button's label: the sentence would squeeze
            // the one-time link out of the row on a phone.
            <p className="mt-2 text-xs font-medium">{t.copyFailed}</p>
          )}
        </div>
      ) : (
        <>
          {state.status === "error" && state.message && (
            <div role="alert" className="mt-3 flex gap-3 rounded-lg bg-lighterror p-4">
              <span aria-hidden="true" className="mt-0.5 text-error">
                <AlertIcon />
              </span>
              <p className="min-w-0 text-sm">{state.message}</p>
            </div>
          )}
          <p className="mt-3 text-sm text-sidebar-foreground">{t.description}</p>
          <form action={formAction} className="mt-3">
            <button
              type="submit"
              disabled={pending}
              className="flex h-10 items-center justify-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
            >
              {pending ? t.sending : t.send}
            </button>
          </form>
        </>
      )}
    </section>
  );
}
