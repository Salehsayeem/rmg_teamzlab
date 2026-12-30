import { Suspense, type ReactNode } from "react";
import Link from "next/link";
import { AlertIcon, SearchIcon } from "@/components/icons";
import { BuyersSkeleton, EmptyState, ErrorState } from "@/components/buyers/BuyerStates";
import { apiFetch } from "@/lib/api";
import { getDict, type Dict, type Lang } from "@/lib/i18n/getDict";
import { can } from "@/lib/perm";
import {
  kindHref,
  kindLabelKey,
  kindListHref,
  MAX_QUERY_LENGTH,
  MIN_QUERY_LENGTH,
  type SearchGroupDto,
  type SearchKind,
} from "@/lib/search";

// Next passes a repeated query parameter as an array (`?q=a&q=b`); the first value wins.
type SearchParams = { q?: string | string[] };

// Sections whose dictionary translates the status words the API sends (keyed lower-case).
// Facilities carry no status; materials carry their category in that slot — data, not a status word.
const STATUS_SECTIONS: Record<SearchKind, keyof Dict | null> = {
  facilities: null,
  users: "users",
  buyers: "buyers",
  orders: "orders",
  styles: "styles",
  materials: null,
  costing: "costing",
  sampling: "sampling",
  production: "production",
  shipment: "shipment",
};

function statusLabel(dict: Dict, kind: SearchKind, status: string): string {
  const section = STATUS_SECTIONS[kind];
  if (!section) return status;
  const words = (dict[section] as { status?: Record<string, string> }).status;
  return words?.[status.toLowerCase()] ?? status;
}

function Notice({ children }: { children: ReactNode }) {
  return (
    <div className="rounded-lg border border-border bg-card p-6 text-sm text-sidebar-foreground">{children}</div>
  );
}

const LINK =
  "underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

/** Streaming child: every runtime read (searchParams, cookies, fetch) sits inside the Suspense boundary. */
async function SearchResults({ sp, lang, dict }: { sp: Promise<SearchParams>; lang: Lang; dict: Dict }) {
  const { q } = await sp;
  const d = dict.search;
  const raw = q ?? "";
  const query = (Array.isArray(raw) ? raw[0] : raw).trim();
  const resultsFor = d.resultsFor.replace("{q}", query);

  // The server answers a too-short or too-long query with a field problem; the page states the
  // rule instead of surfacing an error for something the visitor has not finished typing.
  if (query.length < MIN_QUERY_LENGTH) return <Notice>{d.tooShort}</Notice>;
  if (query.length > MAX_QUERY_LENGTH) return <Notice>{d.tooLong}</Notice>;

  // The material edit screen is edit-gated: a read-only caller's material hits open the list instead.
  const materialEdit = await can("pdm.material.edit");

  let groups: SearchGroupDto[] = [];
  let failed = false;
  try {
    groups = (await apiFetch<{ groups: SearchGroupDto[] }>(`/search?q=${encodeURIComponent(query)}`)).data
      .groups;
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
        <p className="text-sm font-medium">{resultsFor}</p>
        <EmptyState title={d.empty.replace("{q}", query)} body={d.emptyBody} icon={<SearchIcon />} />
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <p className="text-sm font-medium">{resultsFor}</p>
      {groups.map((group, index) => {
        const labelKey = kindLabelKey(group.kind);
        const titleId = `search-group-${index}`;
        const listHref = kindListHref(group.kind);
        return (
          <section key={group.kind} aria-labelledby={titleId} className="rounded-lg border border-border bg-card p-6">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <h2 id={titleId} className="text-base font-semibold">
                {labelKey ? dict[labelKey].title : group.kind}
              </h2>
              {/* A full group may have more matches than the cap shows — offer the list. */}
              {listHref && group.hits.length >= 5 && (
                <Link href={`/${lang}${listHref}`} className={`text-sm ${LINK}`}>
                  {d.viewAll}
                </Link>
              )}
            </div>
            <ul className="mt-3">
              {group.hits.map((hit) => {
                const href = kindHref(group.kind, hit.id, materialEdit);
                const label = hit.status && labelKey ? statusLabel(dict, labelKey, hit.status) : hit.status;
                return (
                  <li
                    key={hit.id}
                    className="flex flex-wrap items-center gap-x-3 gap-y-1 border-b border-border px-2 py-2.5 wrap-anywhere last:border-b-0"
                  >
                    {href ? (
                      <Link href={`/${lang}${href}`} className={`flex flex-wrap items-center gap-x-3 gap-y-1 font-medium ${LINK}`}>
                        <span>{hit.code}</span>
                        {hit.title !== hit.code && (
                          <span dir="auto" className="font-normal text-sidebar-foreground">
                            {hit.title}
                          </span>
                        )}
                      </Link>
                    ) : (
                      <span className="font-medium">{hit.code}</span>
                    )}
                    {hit.status &&
                      (group.kind === "materials" ? (
                        <span className="text-xs text-sidebar-foreground">{hit.status}</span>
                      ) : (
                        <span className="inline-flex items-center gap-1.5 rounded-full bg-muted px-2.5 py-1 text-xs font-medium text-foreground">
                          <span aria-hidden="true" className="size-1.5 rounded-full bg-muted-foreground" />
                          {label}
                        </span>
                      ))}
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
