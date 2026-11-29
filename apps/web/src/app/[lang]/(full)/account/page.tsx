import { Suspense } from "react";
import { redirect } from "next/navigation";
import { BuyersSkeleton } from "@/components/buyers/BuyerStates";
import { getSessionIdentity } from "@/lib/auth";
import { getDict, type Lang } from "@/lib/i18n/getDict";

/** Streaming child: the cookie read sits inside the Suspense boundary (cacheComponents). */
async function AccountCard({ lang }: { lang: Lang }) {
  const identity = await getSessionIdentity();
  if (!identity) redirect(`/${lang}/login`);
  const d = getDict(lang).account;

  const rows: [string, string][] = [
    [d.fields.name, identity.name],
    [d.fields.email, identity.email],
    [d.fields.roles, identity.roles.join(", ")],
    [d.fields.tenant, identity.tenant],
  ];

  return (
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
