"use client";

import { useState, type ChangeEvent, type FormEvent } from "react";
import Link from "next/link";
import { AlertIcon } from "@/components/icons";
import type { Dict, Lang } from "@/lib/i18n/getDict";

/** Client-side checks; the API re-validates everything (accept is anonymous, token is the gate). */
type FieldName = "displayName" | "password" | "confirm";

export function InviteAcceptForm({ lang, dict, token }: { lang: Lang; dict: Dict; token: string }) {
  const t = dict.invite;
  const [pending, setPending] = useState(false);
  const [invalid, setInvalid] = useState(false);
  const [created, setCreated] = useState(false);
  const [banner, setBanner] = useState<string | null>(null);
  const [values, setValues] = useState({ displayName: "", password: "", confirm: "" });
  const [fieldErrors, setFieldErrors] = useState<Partial<Record<FieldName, string>>>({});

  function bind(name: FieldName) {
    return {
      value: values[name],
      onChange: (e: ChangeEvent<HTMLInputElement>) =>
        setValues((prev) => ({ ...prev, [name]: e.target.value })),
      "aria-invalid": fieldErrors[name] ? true : undefined,
      "aria-describedby": fieldErrors[name] ? `invite-${name}-error` : undefined,
    };
  }

  function errorFor(name: FieldName) {
    if (!fieldErrors[name]) return null;
    return (
      <p id={`invite-${name}-error`} className="mt-1 text-xs text-error">
        {fieldErrors[name]}
      </p>
    );
  }

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (pending) return;
    setBanner(null);
    const next: Partial<Record<FieldName, string>> = {};
    if (!values.displayName.trim()) next.displayName = t.errors.required;
    if (!values.password) next.password = t.errors.required;
    else if (values.password.length < 8) next.password = t.errors.shortPassword;
    if (!values.confirm) next.confirm = t.errors.required;
    if (values.password && values.confirm && values.password !== values.confirm) {
      next.password = t.errors.passwordMismatch;
    }
    setFieldErrors(next);
    if (Object.keys(next).length > 0) return;

    setPending(true);
    try {
      const res = await fetch("/api/auth/invite", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ token, displayName: values.displayName.trim(), password: values.password }),
      });
      if (res.ok) {
        setCreated(true); // accept issues NO session — the invitee proceeds to login
        return;
      }
      const problem = (await res.json().catch(() => null)) as {
        code?: string;
        errors?: Record<string, string[]>;
      } | null;
      if (problem?.code === "TOKEN_INVALID") {
        setInvalid(true);
        return;
      }
      if (problem?.code === "VALIDATION_FAILED" && problem.errors && !Array.isArray(problem.errors)) {
        const api: Partial<Record<FieldName, string>> = {};
        for (const name of ["displayName", "password"] as const) {
          const first = problem.errors[name]?.[0];
          if (typeof first === "string") api[name] = first;
        }
        // EMAIL_TAKEN rides the email field but the invite fixes the email — banner it.
        const emailTaken = Boolean(problem.errors.email?.length);
        if (emailTaken) setBanner(t.errors.emailTaken);
        setFieldErrors(api);
        // A problem that names no input of this form (the invite's role was deleted
        // while it was pending → only roleCodes) has nowhere to sit: banner it, or
        // the submit would fail in silence with the button simply re-enabled.
        if (!emailTaken && Object.keys(api).length === 0) setBanner(t.errors.generic);
      } else {
        setBanner(t.errors.generic);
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
        <div className="flex items-center gap-2.5 px-2 pb-6">
          <span
            aria-hidden="true"
            className="flex size-9 items-center justify-center rounded-lg bg-primary text-sm font-semibold text-primary-foreground"
          >
            {dict.app.mark}
          </span>
          <span className="text-base font-semibold tracking-tight">{dict.app.name}</span>
        </div>
        <div className="rounded-lg border border-border bg-card p-6">
          {invalid ? (
            <>
              <h1 className="text-xl font-semibold tracking-tight">{t.invalidTitle}</h1>
              <div role="alert" className="mt-4 flex gap-3 rounded-lg bg-lighterror p-4">
                <span aria-hidden="true" className="mt-0.5 text-error">
                  <AlertIcon />
                </span>
                <p className="min-w-0 text-sm font-medium">{t.invalidBody}</p>
              </div>
              <p className="mt-4 text-sm text-sidebar-foreground">
                <Link
                  href={`/${lang}/login`}
                  className="font-medium text-foreground underline underline-offset-2 hover:no-underline"
                >
                  {t.haveAccount}
                </Link>
              </p>
            </>
          ) : created ? (
            <>
              <h1 className="text-xl font-semibold tracking-tight">{t.successTitle}</h1>
              <p className="mt-1 text-sm text-sidebar-foreground">{t.successBody}</p>
              <p className="mt-4 text-sm text-sidebar-foreground">
                <Link
                  href={`/${lang}/login`}
                  className="font-medium text-foreground underline underline-offset-2 hover:no-underline"
                >
                  {t.signIn}
                </Link>
              </p>
            </>
          ) : (
            <>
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
              <form onSubmit={onSubmit} className="mt-6 flex flex-col gap-4" noValidate>
                <div>
                  <label htmlFor="invite-display-name" className="text-sm font-medium">
                    {t.displayName.label}
                  </label>
                  <input
                    id="invite-display-name"
                    name="displayName"
                    type="text"
                    dir="auto"
                    autoComplete="name"
                    required
                    placeholder={t.displayName.placeholder}
                    className={`mt-1.5 ${control}`}
                    {...bind("displayName")}
                  />
                  {errorFor("displayName")}
                </div>
                <div>
                  <label htmlFor="invite-password" className="text-sm font-medium">
                    {t.password}
                  </label>
                  <input
                    id="invite-password"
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
                  <label htmlFor="invite-confirm" className="text-sm font-medium">
                    {t.confirm}
                  </label>
                  <input
                    id="invite-confirm"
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
              <p className="mt-4 text-sm text-sidebar-foreground">
                <Link
                  href={`/${lang}/login`}
                  className="font-medium text-foreground underline underline-offset-2 hover:no-underline"
                >
                  {t.haveAccount}
                </Link>
              </p>
            </>
          )}
        </div>
      </div>
    </div>
  );
}
