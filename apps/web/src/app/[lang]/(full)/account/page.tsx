import { Suspense } from "react";
import { redirect } from "next/navigation";
import { AlertIcon } from "@/components/icons";
import { BuyersSkeleton, ErrorState } from "@/components/buyers/BuyerStates";
import { VerificationCard } from "@/components/account/VerificationCard";
import { TenantSettingsCard, type TenantSettingsInitial } from "@/components/account/TenantSettingsCard";
import { apiFetch } from "@/lib/api";
import { getSessionIdentity } from "@/lib/auth";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";

/** The account page reads the caller's own row (5R-b: GET /iam/users/current) — every
 *  authed user gets a true verified badge, not just admins. */
async function fetchSelfVerified(): Promise<boolean | undefined> {
  try {
    const { data } = await apiFetch<{ emailVerified?: boolean }>("/iam/users/current");
    return data.emailVerified;
  } catch {
    return undefined;
  }
}

/** Tenant settings prefill (5R-a): the editor reads stored values before force-writing all three. */
async function fetchTenantSettings(): Promise<TenantSettingsInitial | undefined> {
  try {
    const { data } = await apiFetch<TenantSettingsInitial>("/org/tenants/current");
    return data;
  } catch {
    return undefined;
  }
}

/** Streaming child: the cookie read sits inside the Suspense boundary (cacheComponents). */
async function AccountCard({ lang }: { lang: Lang }) {
  const identity = await getSessionIdentity();
  if (!identity) redirect(`/${lang}/login`);
  const dict = getDict(lang);
  const d = dict.account;

  const [verified, canManageSettings] = await Promise.all([
    fetchSelfVerified(),
    can("org.settings.manage"),
  ]);
  const settings = canManageSettings ? await fetchTenantSettings() : undefined;

  const rows: [string, string][] = [
    [d.fields.name, identity.name],
    [d.fields.email, identity.email],
    [d.fields.roles, identity.roles.join(", ")],
    [d.fields.tenant, identity.tenant],
  ];

  return (
    <div className="flex flex-col gap-6">
      <section className="rounded-lg border border-border bg-card p-6">
        <dl className="flex flex-col divide-y divide-border">
          {rows.map(([term, value]) => (
            <div
              key={term}
              className="flex flex-col gap-1 py-3 first:pt-0 last:pb-0 sm:flex-row sm:items-baseline sm:gap-8"
            >
              <dt className="w-44 shrink-0 text-sm font-medium">{term}</dt>
              <dd dir="auto" className="text-sm text-sidebar-foreground">
                {value}
              </dd>
            </div>
          ))}
        </dl>
      </section>
      <VerificationCard lang={lang} dict={dict} email={identity.email} verified={verified} />
      {/* The editor force-writes all three settings, so it only renders on values that
          were really read. A failed prefill is a retry state — never a defaulted form,
          whose next save would silently reset the workspace's maker-checker policy. */}
      {canManageSettings &&
        (settings ? (
          <TenantSettingsCard lang={lang} dict={dict} initial={settings} />
        ) : (
          <section className="rounded-lg border border-border bg-card p-6">
            <h2 className="text-base font-semibold">{d.tenantSettings.title}</h2>
            <ErrorState
              title={d.tenantSettings.states.error}
              body={d.tenantSettings.states.errorBody}
              icon={<AlertIcon />}
              retryHref={`/${lang}/account`}
              retryLabel={d.tenantSettings.states.retry}
            />
          </section>
        ))}
    </div>
  );
}

/** Account page: the session JWT's identity claims (name, email, roles, tenant). */
export default async function AccountPage({ params }: { params: Promise<{ lang: Lang }> }) {
  const { lang } = await params;
  const d = getDict(lang).account;

  return (
    <div className="flex flex-col gap-6">
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{d.title}</h1>
        <p className="mt-1 text-sm text-sidebar-foreground">{d.subtitle}</p>
      </header>
      <Suspense fallback={<BuyersSkeleton label={d.states.loading} />}>
        <AccountCard lang={lang} />
      </Suspense>
    </div>
  );
}
