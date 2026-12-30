import { Suspense } from "react";
import Link from "next/link";
import { AlertIcon, SearchIcon } from "@/components/icons";
import { BuyersSkeleton, EmptyState, ErrorState } from "@/components/buyers/BuyerStates";
import { apiFetch } from "@/lib/api";
import { getDict, type Dict, type Lang } from "@/lib/i18n/getDict";
import { kindHref, kindLabelKey, MIN_QUERY_LENGTH, type SearchGroupDto } from "@/lib/search";

type SearchParams = { q?: string };

/** Streaming child: every runtime read (searchParams, fetch) sits inside the Suspense boundary. */
async function SearchResults({ sp, lang, dict }: { sp: Promise<SearchParams>; lang: Lang; dict: Dict }) {
  const { q } = await sp;
  const d = dict.search;
  const query = (q ?? "").trim();

  // The server answers a too-short query with a field problem; the page states the rule instead
  // of surfacing an error for something the visitor has not finished typing.
  if (query.length < MIN_QUERY_LENGTH) {
    return (
      <div className="rounded-lg border border-border bg-card p-6 text-sm text-sidebar-foreground">
        {d.tooShort}
      </div>
    );
  }

  let groups: SearchGroupDto[] = [];
  let failed = false;
  try {
    groups = (await apiFetch<{ groups: SearchGroupDto[] }>(`/search?q=${encodeURIComponent(query)}`)).data.groups;
  } catch {
    failed = true;
  }

  if (failed) {
    return (
      <ErrorState
        title={d.states.error}
        body={d.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/search?q=${encodeURIComponent(query)}`}
        retryLabel={d.states.retry}
      />
    );
  }

  if (groups.length === 0) {
    return (
      <div className="rounded-lg border border-border bg-card p-6">
        <EmptyState title={d.empty} body={d.emptyBody} icon={<SearchIcon />} />
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-4">
      {groups.map((group, index) => {
        const labelKey = kindLabelKey(group.kind);
        const titleId = `search-group-${index}`;
        return (
          <section key={group.kind} aria-labelledby={titleId} className="rounded-lg border border-border bg-card p-6">
            <h2 id={titleId} className="text-base font-semibold">
              {labelKey ? d.kinds[labelKey] : group.kind}
            </h2>
            <ul className="mt-3">
              {group.hits.map((hit) => {
                // Status is shown as the API spells it: each module owns its own status words
                // and tint mapping, and search lists several modules side by side.
                const href = kindHref(group.kind, hit.id);
                return (
                  <li key={hit.id} className="flex flex-wrap items-center gap-x-3 gap-y-1 border-b border-border px-2 py-2.5 last:border-b-0">
                    {href ? (
                  <Link
                    href={`/${lang}${href}`}
                    className="font-medium underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                  >
                    {hit.code}
                  </Link>
                ) : (
                  <span className="font-medium">{hit.code}</span>
                )}
                {hit.title !== hit.code && (
                  <span dir="auto" className="text-sidebar-foreground">
                    {hit.title}
                  </span>
                )}
                {hit.status && (
                  <span className="inline-flex items-center rounded-full bg-muted px-2.5 py-1 text-xs font-medium text-sidebar-foreground">
                    {hit.status}
                  </span>
                )}
                  </li>
                );
              })}
            </ul>
        </section>
      );
      })}
    </div>
  );
}

export default async function SearchPage({ params, searchParams }: {
  params: Promise<{ lang: Lang }>;
  searchParams: Promise<SearchParams>;
}) {
  const { lang } = await params;
  const dict = getDict(lang);
  const d = dict.search;

  return (
    <div className="flex flex-col gap-6">
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{d.title}</h1>
        <p className="mt-1 text-sm text-sidebar-foreground">{d.subtitle}</p>
      </header>
      <Suspense fallback={<BuyersSkeleton label={d.states.loading} />}>
        <SearchResults sp={searchParams} lang={lang} dict={dict} />
      </Suspense>
    </div>
  );
}
