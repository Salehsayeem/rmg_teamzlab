import { Suspense } from "react";
import Link from "next/link";
import { AlertIcon, ChevronLeftIcon, ChevronRightIcon, InboxIcon, PlusIcon } from "@/components/icons";
import {
  CostingSkeleton,
  CostingStatusBadge,
  DEFAULT_PAGE_SIZE,
  EmptyState,
  ErrorState,
  costingHref,
  NO_CURSOR,
  type CostSheetDto,
} from "@/components/costing/CostingStates";
import { apiFetch } from "@/lib/api";
import { formatMoney } from "@/lib/costing";
import { can } from "@/lib/perm";
import { getDict, type Dict, type Lang } from "@/lib/i18n/getDict";

type SearchParams = { cursor?: string; hist?: string; pageSize?: string };

/** Streaming child: every runtime read (cookies, searchParams, fetch) sits inside the Suspense boundary. */
async function CostingList({ sp, lang, dict }: { sp: Promise<SearchParams>; lang: Lang; dict: Dict }) {
  const search = await sp;
  const pageSize = Math.min(Math.max(Number(search.pageSize) || DEFAULT_PAGE_SIZE, 1), 100);
  const hist = search.hist ? search.hist.split(",") : [];
  const cursor = search.cursor;
  const canCreate = await can("cst.costing.create");
  const d = dict.costing;

  let rows: CostSheetDto[] = [];
  let nextCursor: string | undefined;
  let failed = false;
  try {
    const q = new URLSearchParams({ pageSize: String(pageSize) });
    if (cursor) q.set("cursor", cursor);
    const { data, meta } = await apiFetch<CostSheetDto[]>(`/cst/cost-sheets?${q}`);
    rows = data;
    // PageMeta arrives flat at `meta` (envelope flattened in 6137fb1).
    const pageMeta = meta as { nextCursor?: unknown };
    nextCursor = typeof pageMeta.nextCursor === "string" ? pageMeta.nextCursor : undefined;
  } catch {
    // Network/API failures are the error UI state. The cacheComponents prerender
    // abort cannot land here: every runtime read (searchParams, cookies via can())
    // happens before the try, so inside the try only real fetch failures occur.
    failed = true;
  }

  const retryHref = costingHref(lang, pageSize, cursor, search.hist);

  if (failed) {
    return (
      <ErrorState
        title={d.states.error}
        body={d.states.errorBody}
        icon={<AlertIcon />}
        retryHref={retryHref}
        retryLabel={d.states.retry}
      />
    );
  }

  const newCostingButton = canCreate && (
    <Link
      href={`/${lang}/costing/new`}
      className="flex h-10 items-center gap-2 rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
    >
      <PlusIcon />
      {d.newCosting}
    </Link>
  );

  if (rows.length === 0 && !cursor) {
    return (
      <div className="flex flex-col gap-4">
        {newCostingButton && <div className="flex justify-end">{newCostingButton}</div>}
        <div className="rounded-lg border border-border bg-card p-6">
          <EmptyState title={d.states.empty} body={d.states.emptyBody} icon={<InboxIcon />} />
        </div>
      </div>
    );
  }

  const nextHref = nextCursor
    ? costingHref(lang, pageSize, nextCursor, [...hist, cursor ?? NO_CURSOR].join(","))
    : null;
  const prevMarker = hist[hist.length - 1];
  const prevHref =
    hist.length > 0
      ? costingHref(lang, pageSize, prevMarker === NO_CURSOR ? undefined : prevMarker, hist.slice(0, -1).join(","))
      : null;

  const pageBtn =
    "flex h-10 items-center gap-1.5 rounded-lg border border-border px-3 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";
  const pageBtnOff =
    "flex h-10 items-center gap-1.5 rounded-lg border border-border px-3 text-sm font-medium text-sidebar-foreground opacity-50";

  return (
    <div className="flex flex-col gap-4">
      {newCostingButton && <div className="flex justify-end">{newCostingButton}</div>}
      <section aria-labelledby="costing-table-title" className="rounded-lg border border-border bg-card p-6">
        <h2 id="costing-table-title" className="text-base font-semibold">
          {d.title}
        </h2>
        <div className="mt-4 overflow-x-auto">
          <table className="w-full min-w-[560px] border-collapse text-sm">
            <thead>
              <tr className="border-b border-border text-start">
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.code}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.currency}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.quoted}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.totalCost}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.status}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => (
                <tr key={row.id} className="border-b border-border last:border-b-0">
                  <td className="px-2 py-2.5 font-medium">
                    <Link href={`/${lang}/costing/${row.id}`} className="hover:underline">
                      {row.code}
                    </Link>
                  </td>
                  <td className="px-2 py-2.5 text-sidebar-foreground">{row.currency}</td>
                  <td className="px-2 py-2.5 text-sidebar-foreground">{formatMoney(row.quotedPrice)}</td>
                  <td className="px-2 py-2.5 text-sidebar-foreground">{formatMoney(row.totals.totalCost)}</td>
                  <td className="px-2 py-2.5">
                    <CostingStatusBadge status={row.status} dict={dict} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <div className="mt-4 flex items-center justify-between">
          {prevHref ? (
            <Link href={prevHref} className={pageBtn}>
              <ChevronLeftIcon />
              {d.pagination.prev}
            </Link>
          ) : (
            <span aria-disabled="true" className={pageBtnOff}>
              <ChevronLeftIcon />
              {d.pagination.prev}
            </span>
          )}
          {nextHref ? (
            <Link href={nextHref} className={pageBtn}>
              {d.pagination.next}
              <ChevronRightIcon />
            </Link>
          ) : (
            <span aria-disabled="true" className={pageBtnOff}>
              {d.pagination.next}
              <ChevronRightIcon />
            </span>
          )}
        </div>
      </section>
    </div>
  );
}

export default async function CostingPage({
  params,
  searchParams,
}: {
  params: Promise<{ lang: Lang }>;
  searchParams: Promise<SearchParams>;
}) {
  const { lang } = await params;
  const dict = getDict(lang);
  const d = dict.costing;

  return (
    <div className="flex flex-col gap-6">
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{d.title}</h1>
        <p className="mt-1 text-sm text-sidebar-foreground">{d.subtitle}</p>
      </header>
      <Suspense fallback={<CostingSkeleton label={d.states.loading} />}>
        <CostingList sp={searchParams} lang={lang} dict={dict} />
      </Suspense>
    </div>
  );
}
