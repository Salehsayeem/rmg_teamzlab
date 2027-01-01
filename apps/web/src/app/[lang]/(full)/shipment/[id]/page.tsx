import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { AlertIcon, ChevronLeftIcon } from "@/components/icons";
import { ShipmentActions } from "@/components/shipment/ShipmentActions";
import { PackListCard } from "@/components/shipment/PackListCard";
import {
  ShipmentSkeleton,
  ShipmentStatusBadge,
  ErrorState,
  type ShipmentDto,
} from "@/components/shipment/ShipmentStates";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";
import type { ShipmentPackListDto } from "@/lib/shipment";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

// A localized static shell is impossible here: the skeleton label needs `lang`,
// but the [id] segment is not enumerable, so awaiting params outside Suspense is
// itself the runtime access. instant=false opts out of shell prerendering —
// the route renders blocking instead (documented escape hatch, BOM page pattern).
export const instant = false;

/** ord read shape — only the fields the detail labels consume (structural). */
type OrderRow = { id: string; code: string };

/** org read shape — only the fields the detail labels consume (structural). */
type FacilityRow = { id: string; code: string; name: string | null };

/** Streaming child: fetch + perm reads sit inside the Suspense boundary (cacheComponents). */
async function ShipmentDetail({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang: langName, id } = await params;
  if (!GUID.test(id)) notFound();
  const lang = langName as Lang;
  const dict = getDict(lang);
  const t = dict.shipment;

  // Independent gates (R-FE-3): a user holding edit but not dispatch sees only
  // deliver; dispatch without edit shows only for itself. canEdit shares
  // shp.shipment.edit with deliver — the edit link is Draft-status-gated too.
  const canDispatch = await can("shp.shipment.dispatch");
  const canEdit = await can("shp.shipment.edit");

  let shipment: ShipmentDto | undefined;
  let failed = false;
  try {
    shipment = (await apiFetch<ShipmentDto>(`/shp/shipments/${id}`)).data;
  } catch (e) {
    // 404 -> the not-found UI; any other failure (network, 5xx) -> the error state.
    // The prerender abort cannot land here: params and cookies (can()) are read before the try.
    if (e instanceof ApiError && e.status === 404) notFound();
    failed = true;
  }

  if (failed || !shipment) {
    return (
      <ErrorState
        title={t.states.error}
        body={t.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/shipment/${id}`}
        retryLabel={t.states.retry}
      />
    );
  }

  // The pack list (plan ruling R-SHP-1) is core content of its own card, not a label:
  // a failed read is stated inside that card and the rest of the shipment still renders.
  // Started before the label lookups so the reads overlap — it only needs the id.
  const packListRead = apiFetch<ShipmentPackListDto>(`/shp/shipments/${id}/pack-list`)
    .then((result) => result.data, () => undefined);

  // Display labels only — failure degrades to the raw ids (R-FE-7): a user with
  // shp.shipment.read but no ord/org read still gets the full shipment.
  let orderLabel = shipment.customerOrderId;
  try {
    orderLabel = ((await apiFetch<OrderRow>(`/ord/customer-orders/${shipment.customerOrderId}`)).data).code;
  } catch {
    // keep the raw id
  }

  let facilityLabel: string | null = null;
  if (shipment.facilityId) {
    facilityLabel = shipment.facilityId;
    try {
      const facilities = (await apiFetch<FacilityRow[]>("/org/facilities")).data;
      const facility = facilities.find((row) => row.id === shipment.facilityId);
      if (facility) facilityLabel = facility.name ? `${facility.code} · ${facility.name}` : facility.code;
    } catch {
      // keep the raw id
    }
  }
  const packList = await packListRead;

  // House style: raw UTC strings truncated to the minute (list + audit precedent).
  const ts = (value: string | null) => (value ? value.slice(0, 16).replace("T", " ") : "—");

  return (
    <div className="flex flex-col gap-6">
      <div>
        <Link
          href={`/${lang}/shipment`}
          className="inline-flex h-10 items-center gap-1.5 rounded-lg text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          <ChevronLeftIcon />
          {t.detail.back}
        </Link>
      </div>
      <header className="flex flex-wrap items-center justify-between gap-2">
        <div>
          <h1 className="text-xl font-semibold tracking-tight">{shipment.code}</h1>
          <p dir="auto" className="mt-1 text-sm text-sidebar-foreground">{orderLabel}</p>
        </div>
        <div className="flex items-center gap-2">
          {shipment.status === "Draft" && canEdit && (
            <Link
              href={`/${lang}/shipment/${id}/edit`}
              className="flex h-10 items-center rounded-lg border border-border px-4 text-sm font-medium transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
            >
              {t.detail.edit}
            </Link>
          )}
          <ShipmentStatusBadge status={shipment.status} dict={dict} />
        </div>
      </header>
      <section className="rounded-lg border border-border bg-card p-6">
        <h2 className="text-base font-semibold">{t.detail.facts}</h2>
        <dl className="mt-4 grid grid-cols-1 gap-x-8 gap-y-4 sm:grid-cols-2 xl:grid-cols-3">
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.code}</dt>
            <dd className="mt-0.5 font-medium">{shipment.code}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.customerOrder}</dt>
            <dd dir="auto" className="mt-0.5 font-medium">{orderLabel}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.facility}</dt>
            <dd dir="auto" className="mt-0.5 font-medium">{facilityLabel ?? "—"}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.cartons}</dt>
            <dd className="mt-0.5 font-medium">{shipment.cartons}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.shipmentDate}</dt>
            <dd className="mt-0.5 font-medium">{shipment.shipmentDate}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.carrier}</dt>
            <dd dir="auto" className="mt-0.5 font-medium">{shipment.carrier ?? "—"}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.consignmentNo}</dt>
            <dd dir="auto" className="mt-0.5 font-medium">{shipment.consignmentNo ?? "—"}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.dispatched}</dt>
            <dd className="mt-0.5 font-medium">{ts(shipment.dispatchedAtUtc)}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.delivered}</dt>
            <dd className="mt-0.5 font-medium">{ts(shipment.deliveredAtUtc)}</dd>
          </div>
        </dl>
      </section>
      <PackListCard
        lang={lang}
        dict={dict}
        shipmentId={shipment.id}
        cartons={shipment.cartons}
        packList={packList}
        canEdit={canEdit}
      />
      <ShipmentActions
        lang={lang}
        dict={dict}
        shipmentId={shipment.id}
        status={shipment.status}
        canDispatch={canDispatch}
        canDeliver={canEdit}
      />
    </div>
  );
}

export default async function ShipmentDetailPage({ params }: { params: Promise<{ lang: string; id: string }> }) {
  // Only `lang` is read here so the per-language static shell can prerender; the
  // [id] value is runtime data and is consumed inside the Suspense boundary below.
  const { lang } = await params;
  return (
    <Suspense fallback={<ShipmentSkeleton label={getDict(lang as Lang).shipment.states.loading} />}>
      <ShipmentDetail params={params} />
    </Suspense>
  );
}
