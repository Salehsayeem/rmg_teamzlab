"use client";

import { useEffect, useState, type FormEvent } from "react";
import { AlertIcon } from "@/components/icons";
import { LangSwitch } from "@/components/shell/LangSwitch";
import { claimOverlay, isTopmost, releaseOverlay } from "@/lib/dialogKeys";
import type { Dict, Lang } from "@/lib/i18n/getDict";

/** Problem code -> dict key for the banner message; unknown codes fall back to generic. */
const ERROR_KEY: Record<string, keyof Dict["login"]["errors"]> = {
  INVALID_CREDENTIALS: "invalidCredentials",
  RATE_LIMITED: "rateLimited",
  NETWORK: "network",
};

// Demo quick sign-in credentials (Seeder.DefaultAdminPassword); demo app, plain constant is fine.
const DEMO_PASSWORD = "Admin#12345";
const DEMO_USERS = [
  { email: "admin@tzl.demo", role: "admin" },
  { email: "merchandiser@tzl.demo", role: "merchandiser" },
  { email: "approver@tzl.demo", role: "approver" },
] as const;

export function LoginForm({ lang, dict }: { lang: Lang; dict: Dict }) {
  const t = dict.login;
  const [pending, setPending] = useState(false);
  const [banner, setBanner] = useState<{ message: string; details: string[] } | null>(null);
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [tenants, setTenants] = useState<{ tenantId: string; tenantName: string }[] | null>(null);
  const [tenantId, setTenantId] = useState("");

  // Single login path for manual submit and quick sign-in: same fetch, banner and redirect.
  async function doLogin(mail: string, pass: string, chosenTenant?: string) {
    if (pending) return;
    setPending(true);
    setBanner(null);
    try {
      const res = await fetch("/api/auth/login", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(
          chosenTenant
            ? { email: mail, password: pass, tenantId: chosenTenant }
            : { email: mail, password: pass },
        ),
      });
      if (res.ok) {
        const body = (await res.json().catch(() => null)) as {
          data?: {
            status?: string;
            tenantOptions?: { tenantId: string; tenantName: string }[];
          };
        } | null;
        // Same email verified in several tenants: DATA envelope, not an error —
        // switch to the picker and re-POST with the chosen tenantId on submit.
        if (body?.data?.status === "ambiguous") {
          const options = body.data.tenantOptions ?? [];
          setTenants(options);
          setTenantId(options[0]?.tenantId ?? "");
          setPending(false);
          return;
        }
        // Full document navigation: the session cookie must be re-read server-side,
        // and a fresh page guarantees no client form state survives the auth boundary
        // (router.replace kept this component mounted with its pending state).
        // eslint-disable-next-line @next/next/no-location-assign-relative-destination
        window.location.assign(`/${lang}/dashboard`);
        return;
      }
      // A failed re-post can only mean wrong credentials: unwind the picker so
      // the password can be corrected under the normal error banner.
      setTenants(null);
      const problem = (await res.json().catch(() => null)) as {
        code?: string;
        errors?: string[];
      } | null;
      const key = problem?.code ? ERROR_KEY[problem.code] : undefined;
      setBanner({ message: t.errors[key ?? "generic"], details: problem?.errors ?? [] });
    } catch {
      setTenants(null);
      setBanner({ message: t.errors.network, details: [] });
    }
    setPending(false);
  }

  // Escape unwinds the tenant picker back to the plain form (house overlay
  // discipline: claim while open, only the topmost overlay owns the keys).
  const picking = tenants !== null;
  useEffect(() => {
    if (!picking) return;
    const overlay = claimOverlay();
    const onKey = (event: KeyboardEvent) => {
      if (!isTopmost(overlay)) return;
      if (event.key === "Escape") {
        event.preventDefault();
        setTenants(null);
      }
    };
    document.addEventListener("keydown", onKey);
    return () => {
      document.removeEventListener("keydown", onKey);
      releaseOverlay(overlay);
    };
  }, [picking]);

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    await doLogin(email, password, tenants ? tenantId : undefined);
  }

  function quickSignIn(mail: string) {
    setEmail(mail);
    setPassword(DEMO_PASSWORD);
    void doLogin(mail, DEMO_PASSWORD);
  }

  const control =
    "h-10 w-full rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";
  const quickButton =
    "h-9 flex-1 rounded-lg border border-border bg-background px-2 text-sm font-medium text-foreground transition-colors hover:bg-sidebar-accent disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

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
              <div className="min-w-0 text-sm">
                <p className="font-medium">{banner.message}</p>
                {banner.details.length > 0 && (
                  <ul className="mt-1 list-inside list-disc text-sidebar-foreground">
                    {banner.details.map((detail, index) => (
                      <li key={`${detail}-${index}`}>{detail}</li>
                    ))}
                  </ul>
                )}
              </div>
            </div>
          )}
          <form onSubmit={onSubmit} className="mt-6 flex flex-col gap-4" noValidate>
            {tenants ? (
              <fieldset className="flex flex-col gap-2">
                <legend className="text-sm font-medium">{t.tenantPicker.title}</legend>
                {tenants.map((tenant) => (
                  <label
                    key={tenant.tenantId}
                    className="flex items-center gap-2 rounded-lg border border-input px-3 py-2 text-sm text-foreground transition-colors hover:bg-sidebar-accent focus-within:outline-2 focus-within:outline-offset-2 focus-within:outline-ring"
                  >
                    <input
                      type="radio"
                      name="login-tenant"
                      value={tenant.tenantId}
                      checked={tenantId === tenant.tenantId}
                      onChange={() => setTenantId(tenant.tenantId)}
                    />
                    {tenant.tenantName}
                  </label>
                ))}
              </fieldset>
            ) : (
              <>
                <div>
                  <label htmlFor="login-email" className="text-sm font-medium">
                    {t.email.label}
                  </label>
                  <input
                    id="login-email"
                    name="email"
                    type="email"
                    autoComplete="email"
                    required
                    value={email}
                    onChange={(e) => setEmail(e.target.value)}
                    placeholder={t.email.placeholder}
                    className={`mt-1.5 ${control}`}
                  />
                </div>
                <div>
                  <label htmlFor="login-password" className="text-sm font-medium">
                    {t.password.label}
                  </label>
                  <input
                    id="login-password"
                    name="password"
                    type="password"
                    autoComplete="current-password"
                    required
                    value={password}
                    onChange={(e) => setPassword(e.target.value)}
                    placeholder={t.password.placeholder}
                    className={`mt-1.5 ${control}`}
                  />
                </div>
              </>
            )}
            <button
              type="submit"
              disabled={pending}
              className="mt-2 flex h-10 items-center justify-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-opacity hover:opacity-90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
            >
              {pending ? t.submitting : tenants ? t.tenantPicker.submit : t.submit}
            </button>
          </form>
          <div className="mt-4">
            <p className="text-sm text-sidebar-foreground">{t.quickLabel}</p>
            <div role="group" aria-label={t.quickLabel} className="mt-2 flex gap-2">
              {DEMO_USERS.map((user) => (
                <button
                  key={user.email}
                  type="button"
                  disabled={pending}
                  onClick={() => quickSignIn(user.email)}
                  className={quickButton}
                >
                  {t.quickRoles[user.role]}
                </button>
              ))}
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
