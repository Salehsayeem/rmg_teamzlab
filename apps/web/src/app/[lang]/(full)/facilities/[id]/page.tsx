import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { AlertIcon, ChevronLeftIcon } from "@/components/icons";
import { BuyersSkeleton, ErrorState } from "@/components/buyers/BuyerStates";
import { ApiError, apiFetch } from "@/lib/api";
import { getDict, type Lang } from "@/lib/i18n/getDict";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export const instant = false;

/** Streaming child: fetch + the [id] runtime read sit inside the Suspense boundary (cacheComponents). */
async function FacilityDetail({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang: langName, id } = await params;
  if (!GUID.test(id)) notFound();
  const lang = langName as Lang;
  const dict = getDict(lang);
  const d = dict.facilities;

  let facility: Awaited<ReturnType<typeof fetchFacility>> | undefined;
  let failed = false;
  try {
    facility = await fetchFacility(id);
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) notFound();
    failed = true;
  }

  if (failed || !facility) {
    return (
      <ErrorState
        title={d.states.error}
        body={d.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/facilities/${id}`}
        retryLabel={d.states.retry}
      />
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <div>
        <Link
          href={`/${lang}/facilities`}
          className="inline-flex h-10 items-center gap-1.5 rounded-lg text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          <ChevronLeftIcon />
          {d.detail.back}
        </Link>
      </div>
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{facility.name}</h1>
        <p className="mt-1 text-sm text-sidebar-foreground">{facility.code}</p>
      </header>
      <section className="rounded-lg border border-border bg-card p-6">
        <h2 className="text-base font-semibold">{d.detail.facts}</h2>
        <dl className="mt-4 grid grid-cols-1 gap-x-8 gap-y-4 sm:grid-cols-2 xl:grid-cols-3">
          <div>
            <dt className="text-sm text-sidebar-foreground">{d.detail.fields.code}</dt>
            <dd className="mt-0.5 font-medium">{facility.code}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{d.detail.fields.name}</dt>
            <dd dir="auto" className="mt-0.5 font-medium">{facility.name}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{d.detail.fields.timezone}</dt>
            <dd className="mt-0.5 font-medium">{facility.timezone}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{d.detail.fields.address}</dt>
            <dd dir="auto" className="mt-0.5 font-medium">{facility.address ?? "—"}</dd>
          </div>
        </dl>
      </section>
    </div>
  );
}

function fetchFacility(id: string) {
  return apiFetch<{ id: string; code: string; name: string; timezone: string; address: string | null }>(
    `/org/facilities/${id}`,
  ).then((r) => r.data);
}

export default async function FacilityDetailPage({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang } = await params;
  return (
    <Suspense fallback={<BuyersSkeleton label={getDict(lang as Lang).facilities.states.loading} />}>
      <FacilityDetail params={params} />
    </Suspense>
  );
}
