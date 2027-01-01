"use client";

import { useState, type ChangeEvent, type FormEvent } from "react";
import { useRouter } from "next/navigation";
import Link from "next/link";
import { AlertIcon } from "@/components/icons";
import { LangSwitch } from "@/components/shell/LangSwitch";
import type { Dict, Lang } from "@/lib/i18n/getDict";

/** Client-side checks can also flag the confirm field; API field errors use the three API names. */
type FieldName = "tenantName" | "email" | "password" | "confirm";

export function SignupForm({ lang, dict }: { lang: Lang; dict: Dict }) {
  const t = dict.signup;
  const router = useRouter();
  const [pending, setPending] = useState(false);
  const [banner, setBanner] = useState<string | null>(null);
  const [verifyUrl, setVerifyUrl] = useState<string | null>(null);
  const [copyState, setCopyState] = useState<"idle" | "copied" | "failed">("idle");
  const [values, setValues] = useState({ tenantName: "", email: "", password: "", confirm: "" });
  const [fieldErrors, setFieldErrors] = useState<Partial<Record<FieldName, string>>>({});

  function bind(name: FieldName) {
    return {
      value: values[name],
      onChange: (e: ChangeEvent<HTMLInputElement>) =>
        setValues((prev) => ({ ...prev, [name]: e.target.value })),
      "aria-invalid": fieldErrors[name] ? true : undefined,
      "aria-describedby": fieldErrors[name] ? `signup-${name}-error` : undefined,
    };
  }

  function errorFor(name: FieldName) {
    if (!fieldErrors[name]) return null;
    return (
      <p id={`signup-${name}-error`} className="mt-1 text-xs text-error">
        {fieldErrors[name]}
      </p>
    );
  }

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending) return;
    setBanner(null);
    const next: Partial<Record<FieldName, string>> = {};
    if (!values.tenantName.trim()) next.tenantName = t.errors.required;
    if (!values.email.trim()) next.email = t.errors.required;
    if (!values.password) next.password = t.errors.required;
    if (!values.confirm) next.confirm = t.errors.required;
    if (values.password && values.confirm && values.password !== values.confirm) {
      next.password = t.errors.passwordMismatch;
    }
    setFieldErrors(next);
    if (Object.keys(next).length > 0) return;

    setPending(true);
    try {
      const res = await fetch("/api/auth/signup", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ tenantName: values.tenantName, email: values.email, password: values.password }),
      });
      // The body is read exactly once — a Response cannot be read twice — so the parsed
      // answer serves both the success path and the failure path (InviteAcceptForm's shape).
      const payload = (await res.json().catch(() => null)) as {
        ok?: boolean;
        verifyUrl?: string | null;
        code?: string;
        errors?: Record<string, string[]> | string[];
      } | null;
      if (res.ok) {
        // verifyUrl renders once here (dev mode); the session cookie is already set by the proxy.
        if (payload?.verifyUrl) setVerifyUrl(payload.verifyUrl);
        else router.replace(`/${lang}/dashboard`);
        return;
      }
      if (payload?.code === "VALIDATION_FAILED" && payload.errors && !Array.isArray(payload.errors)) {
        const api: Partial<Record<FieldName, string>> = {};
        for (const name of ["tenantName", "email", "password"] as const) {
          const first = payload.errors[name]?.[0];
          if (typeof first === "string") api[name] = first;
        }
        setFieldErrors(api);
      } else {
        setBanner(payload?.code === "NETWORK" ? t.errors.network : t.errors.generic);
      }
    } catch {
      setBanner(t.errors.network);
    }
    setPending(false);
  }

  const control =
    "h-10 w-full rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

  return (
    <div className="flex min-h-screen items-center justify-center p-6">
      <div className="w-full max-w-[400px]">
        <div className="flex items-center justify-between gap-2.5 px-2 pb-6">
          <span
            aria-hidden="true"
            className="flex size-9 items-center justify-center rounded-lg bg-primary text-sm font-semibold text-primary-foreground"
          >
            {dict.app.mark}
          </span>
          <span className="text-base font-semibold tracking-tight">{dict.app.name}</span>
          <LangSwitch lang={lang} dict={dict} />
        </div>
        <div className="rounded-lg border border-border bg-card p-6">
          <h1 className="text-xl font-semibold tracking-tight">{t.title}</h1>
          <p className="mt-1 text-sm text-sidebar-foreground">{t.subtitle}</p>
          {banner && (
            <div role="alert" className="mt-4 flex gap-3 rounded-lg bg-lighterror p-4">
              <span aria-hidden="true" className="mt-0.5 text-error">
                <AlertIcon />
              </span>
              <p className="min-w-0 text-sm font-medium">{banner}</p>
            </div>
          )}
          {verifyUrl && (
            <div role="status" className="mt-4 rounded-lg bg-lightsuccess p-4">
              <p className="text-sm font-semibold">{t.verifyBanner.title}</p>
              <p className="mt-1 text-xs text-sidebar-foreground">{t.verifyBanner.note}</p>
              <div className="mt-2 flex gap-2">
                <input
                  readOnly
                  value={verifyUrl}
                  aria-label={t.verifyBanner.title}
                  onFocus={(e) => e.currentTarget.select()}
                  className={`${control} min-w-0 flex-1 font-mono text-xs`}
                />
                <button
                  type="button"
                  onClick={async () => {
                    try {
                      await navigator.clipboard.writeText(verifyUrl);
                      setCopyState("copied");
                      setTimeout(() => setCopyState("idle"), 2000);
                    } catch {
                      // Clipboard refused (permissions policy, insecure context): say so —
                      // claiming "Copied" for a one-time link that is not on the clipboard
                      // loses it for good. The readonly input stays select-and-copy.
                      setCopyState("failed");
                    }
                  }}
                  className="h-10 shrink-0 rounded-lg border border-border bg-background px-3 text-sm font-medium hover:bg-muted focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                >
                  {copyState === "copied" ? t.verifyBanner.copied : t.verifyBanner.copy}
                </button>
              </div>
              {copyState === "failed" && (
                // A line under the link, not the button's label: the sentence would squeeze
                // the one-time link out of the row on a phone. The banner is a live region,
                // so the line is announced as it appears.
                <p className="mt-2 text-xs font-medium">{t.verifyBanner.copyFailed}</p>
              )}
              <button
                type="button"
                onClick={() => router.replace(`/${lang}/dashboard`)}
                className="mt-3 flex h-10 w-full items-center justify-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-opacity hover:opacity-90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
              >
                {t.verifyBanner.continue}
              </button>
            </div>
          )}
          {!verifyUrl && (
          <form onSubmit={onSubmit} className="mt-6 flex flex-col gap-4" noValidate>
            <div>
              <label htmlFor="signup-tenant-name" className="text-sm font-medium">
                {t.workspace.label}
              </label>
              <input
                id="signup-tenant-name"
                name="tenantName"
                type="text"
                dir="auto"
                autoComplete="organization"
                required
                placeholder={t.workspace.placeholder}
                className={`mt-1.5 ${control}`}
                {...bind("tenantName")}
              />
              {errorFor("tenantName")}
            </div>
            <div>
              <label htmlFor="signup-email" className="text-sm font-medium">
                {t.email}
              </label>
              <input
                id="signup-email"
                name="email"
                type="email"
                autoComplete="email"
                required
                className={`mt-1.5 ${control}`}
                {...bind("email")}
              />
              {errorFor("email")}
            </div>
            <div>
              <label htmlFor="signup-password" className="text-sm font-medium">
                {t.password}
              </label>
              <input
                id="signup-password"
                name="password"
                type="password"
                autoComplete="new-password"
                required
                className={`mt-1.5 ${control}`}
                {...bind("password")}
              />
              {errorFor("password")}
            </div>
            <div>
              <label htmlFor="signup-confirm" className="text-sm font-medium">
                {t.confirm}
              </label>
              <input
                id="signup-confirm"
                name="confirm"
                type="password"
                autoComplete="new-password"
                required
                className={`mt-1.5 ${control}`}
                {...bind("confirm")}
              />
              {errorFor("confirm")}
            </div>
            <button
              type="submit"
              disabled={pending}
              className="mt-2 flex h-10 items-center justify-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-opacity hover:opacity-90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
            >
              {pending ? t.submitting : t.submit}
            </button>
          </form>
          )}
          <p className="mt-4 text-sm text-sidebar-foreground">
            {/* #1c2536 on white = 14.9:1. No brand tint on hover either: text-primary (#5d87ff)
                is 3.29:1 on white, below the 4.5 floor — under the pointer as much as at
                rest. The underline is the affordance; it drops on hover, as on the app's
                other foreground links. */}
            <Link
              href={`/${lang}/login`}
              className="font-medium text-foreground underline underline-offset-2 hover:no-underline"
            >
              {t.haveAccount}
            </Link>
          </p>
        </div>
      </div>
    </div>
  );
}
