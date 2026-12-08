import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { AlertIcon, ChevronLeftIcon } from "@/components/icons";
import { CreateShipmentPanel, type RefOption } from "@/components/shipment/CreateShipmentPanel";
import { ShipmentSkeleton, ErrorState, type ShipmentDto } from "@/components/shipment/ShipmentStates";
import { updateShipment } from "@/lib/actions/shipment";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

// Mirrors the detail page: the id read is runtime access, so the route renders blocking.
export const instant = false;

/** ord read shape — only the fields the edit form consumes (structural). */
type OrderRow = { id: string; code: string; status: string };

/** org read shape — only the fields the facility select consumes (structural). */
type FacilityRow = { id: string; code: string; name: string | null };

/** Streaming child: fetch + perm reads sit inside the Suspense boundary (cacheComponents). */
async function ShipmentEdit({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang: langName, id } = await params;
  if (!GUID.test(id)) notFound();
  const lang = langName as Lang;
  const dict = getDict(lang);
  const t = dict.shipment;

  if (!(await can("shp.shipment.edit"))) {
    return (
      <p role="alert" className="rounded-lg border border-border bg-card p-6 text-sm">
        {t.errors.generic}
      </p>
    );
  }

  let shipment: ShipmentDto | undefined;
  let orderOptions: RefOption[] = [];
  let facilityOptions: RefOption[] = [];
  let failed = false;
  try {
    shipment = (await apiFetch<ShipmentDto>(`/shp/shipments/${id}`)).data;
    // Reference-data reads degrade (R-FE-7) — mirror shipment/new's shaping:
    // Confirmed orders only (you ship a Confirmed order, never a Draft), the
    // order code as the option label; facilities as `code · name`.
    const orders = (await apiFetch<OrderRow[]>("/ord/customer-orders?pageSize=100")).data;
    orderOptions = orders
      .filter((order) => order.status === "Confirmed")
      .map((order) => ({ id: order.id, label: order.code }))
      .sort((a, b) => a.label.localeCompare(b.label));
    const facilityRows = (await apiFetch<FacilityRow[]>("/org/facilities")).data;
    facilityOptions = facilityRows
      .map((facility) => ({
        id: facility.id,
        label: facility.name ? `${facility.code} · ${facility.name}` : facility.code,
      }))
      .sort((a, b) => a.label.localeCompare(b.label));
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) notFound();
    failed = true;
  }

  if (failed || !shipment) {
    return (
      <ErrorState
        title={t.states.error}
        body={t.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/shipment/${id}/edit`}
        retryLabel={t.states.retry}
      />
    );
  }

  if (shipment.status !== "Draft") {
    return (
      <p role="alert" className="rounded-lg border border-border bg-card p-6 text-sm">
        {t.errors.invalidState}
      </p>
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <div>
        <Link
          href={`/${lang}/shipment/${id}`}
          className="inline-flex h-10 items-center gap-1.5 rounded-lg text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          <ChevronLeftIcon />
          {t.detail.back}
        </Link>
      </div>
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{t.form.editTitle}</h1>
      </header>
      <CreateShipmentPanel
        lang={lang}
        dict={dict}
        orders={orderOptions}
        facilities={facilityOptions}
        action={updateShipment.bind(null, lang, id)}
        initial={{
          customerOrderId: shipment.customerOrderId,
          facilityId: shipment.facilityId ?? "",
          cartons: String(shipment.cartons),
          shipmentDate: shipment.shipmentDate,
          carrier: shipment.carrier ?? "",
          consignmentNo: shipment.consignmentNo ?? "",
          revision: shipment.revision,
        }}
        submitLabel={t.form.update}
        cancelHref={`/${lang}/shipment/${id}`}
      />
    </div>
  );
}

export default async function ShipmentEditPage({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang } = await params;
  return (
    <Suspense fallback={<ShipmentSkeleton label={getDict(lang as Lang).shipment.states.loading} />}>
      <ShipmentEdit params={params} />
    </Suspense>
  );
}
