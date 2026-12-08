import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { AlertIcon, ChevronLeftIcon } from "@/components/icons";
import { BuyersSkeleton, ErrorState, type BuyerDto } from "@/components/buyers/BuyerStates";
import { BuyerForm } from "@/components/buyers/BuyerForm";
import { updateBuyer } from "@/lib/actions/buyers";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

// Mirrors the detail page: the [id] read is runtime access, so the route
// renders blocking instead of prerendering a shell.
export const instant = false;

/** Streaming child: fetch + perm read sit inside the Suspense boundary (cacheComponents). */
async function BuyerEdit({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang: langName, id } = await params;
  if (!GUID.test(id)) notFound();
  const lang = langName as Lang;
  const dict = getDict(lang);
  const d = dict.buyers;

  if (!(await can("ord.buyer.manage"))) {
    return (
      <p role="alert" className="rounded-lg border border-border bg-card p-6 text-sm">
        {d.detail.editDenied}
      </p>
    );
  }

  let buyer: BuyerDto | undefined;
  let failed = false;
  try {
    buyer = (await apiFetch<BuyerDto>(`/ord/buyers/${id}`)).data;
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) notFound();
    failed = true;
  }

  if (failed || !buyer) {
    return (
      <ErrorState
        title={d.states.error}
        body={d.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/buyers/${id}/edit`}
        retryLabel={d.states.retry}
      />
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <div>
        <Link
          href={`/${lang}/buyers/${id}`}
          className="inline-flex h-10 items-center gap-1.5 rounded-lg text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          <ChevronLeftIcon />
          {d.detail.back}
        </Link>
      </div>
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{d.form.editTitle}</h1>
      </header>
      <BuyerForm
        lang={lang}
        dict={dict}
        action={updateBuyer.bind(null, lang, id)}
        initial={{
          code: buyer.code,
          name: buyer.name,
          country: buyer.country,
          currency: buyer.currency,
          revision: buyer.revision,
          contacts: buyer.contacts,
        }}
        submitLabel={d.form.update}
        cancelHref={`/${lang}/buyers/${id}`}
      />
    </div>
  );
}

export default async function BuyerEditPage({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang } = await params;
  return (
    <Suspense fallback={<BuyersSkeleton label={getDict(lang as Lang).buyers.states.loading} />}>
      <BuyerEdit params={params} />
    </Suspense>
  );
}
