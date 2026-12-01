import { Suspense } from "react";
import Link from "next/link";
import { AlertIcon, ChevronLeftIcon, ChevronRightIcon, InboxIcon, PlusIcon } from "@/components/icons";
import {
  ShipmentSkeleton,
  ShipmentStatusBadge,
  DEFAULT_PAGE_SIZE,
  EmptyState,
  ErrorState,
  shipmentHref,
  NO_CURSOR,
  type ShipmentDto,
} from "@/components/shipment/ShipmentStates";
import { apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Dict, type Lang } from "@/lib/i18n/getDict";

type SearchParams = { cursor?: string; hist?: string; pageSize?: string };

/** Streaming child: every runtime read (cookies, searchParams, fetch) sits inside the Suspense boundary. */
async function ShipmentList({ sp, lang, dict }: { sp: Promise<SearchParams>; lang: Lang; dict: Dict }) {
  const search = await sp;
  const pageSize = Math.min(Math.max(Number(search.pageSize) || DEFAULT_PAGE_SIZE, 1), 100);
  const hist = search.hist ? search.hist.split(",") : [];
  const cursor = search.cursor;
  const canCreate = await can("shp.shipment.create");
  const d = dict.shipment;

  let rows: ShipmentDto[] = [];
  let nextCursor: string | undefined;
  let failed = false;
  try {
    const q = new URLSearchParams({ pageSize: String(pageSize) });
    if (cursor) q.set("cursor", cursor);
    const { data, meta } = await apiFetch<ShipmentDto[]>(`/shp/shipments?${q}`);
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

  const retryHref = shipmentHref(lang, pageSize, cursor, search.hist);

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

  const newShipmentButton = canCreate && (
    <Link
      href={`/${lang}/shipment/new`}
      className="flex h-10 items-center gap-2 rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
    >
      <PlusIcon />
      {d.newShipment}
    </Link>
  );

  if (rows.length === 0 && !cursor) {
    return (
      <div className="flex flex-col gap-4">
        {newShipmentButton && <div className="flex justify-end">{newShipmentButton}</div>}
        <div className="rounded-lg border border-border bg-card p-6">
          <EmptyState title={d.states.empty} body={d.states.emptyBody} icon={<InboxIcon />} />
        </div>
      </div>
    );
  }

  const nextHref = nextCursor
    ? shipmentHref(lang, pageSize, nextCursor, [...hist, cursor ?? NO_CURSOR].join(","))
    : null;
  const prevMarker = hist[hist.length - 1];
  const prevHref =
    hist.length > 0
      ? shipmentHref(lang, pageSize, prevMarker === NO_CURSOR ? undefined : prevMarker, hist.slice(0, -1).join(","))
      : null;

  const pageBtn =
    "flex h-10 items-center gap-1.5 rounded-lg border border-border px-3 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";
  const pageBtnOff =
    "flex h-10 items-center gap-1.5 rounded-lg border border-border px-3 text-sm font-medium text-sidebar-foreground opacity-50";

  return (
    <div className="flex flex-col gap-4">
      {newShipmentButton && <div className="flex justify-end">{newShipmentButton}</div>}
      <section aria-labelledby="shipment-table-title" className="rounded-lg border border-border bg-card p-6">
        <h2 id="shipment-table-title" className="text-base font-semibold">
          {d.title}
        </h2>
        <div className="mt-4 overflow-x-auto">
          <table className="w-full min-w-[560px] border-collapse text-sm">
            <thead>
              <tr className="border-b border-border text-start">
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.code}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.consignmentNo}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.cartons}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.shipmentDate}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{d.table.status}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => (
                <tr key={row.id} className="border-b border-border last:border-b-0">
                  <td className="px-2 py-2.5 font-medium">
                    <Link href={`/${lang}/shipment/${row.id}`} className="hover:underline" dir="auto">
                      {row.code}
                    </Link>
                  </td>
                  <td className="px-2 py-2.5 text-sidebar-foreground" dir="auto">{row.consignmentNo ?? "—"}</td>
                  <td className="px-2 py-2.5 text-sidebar-foreground">{row.cartons}</td>
                  <td className="px-2 py-2.5 text-sidebar-foreground">{row.shipmentDate}</td>
                  <td className="px-2 py-2.5">
                    <ShipmentStatusBadge status={row.status} dict={dict} />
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

export default async function ShipmentPage({
  params,
  searchParams,
}: {
  params: Promise<{ lang: Lang }>;
  searchParams: Promise<SearchParams>;
}) {
  const { lang } = await params;
  const dict = getDict(lang);
  const d = dict.shipment;

  return (
    <div className="flex flex-col gap-6">
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{d.title}</h1>
        <p className="mt-1 text-sm text-sidebar-foreground">{d.subtitle}</p>
      </header>
      <Suspense fallback={<ShipmentSkeleton label={d.states.loading} />}>
        <ShipmentList sp={searchParams} lang={lang} dict={dict} />
      </Suspense>
    </div>
  );
}
