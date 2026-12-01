import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { AlertIcon, ChevronLeftIcon } from "@/components/icons";
import { CreateShipmentPanel, type RefOption } from "@/components/shipment/CreateShipmentPanel";
import { ShipmentSkeleton, ErrorState } from "@/components/shipment/ShipmentStates";
import { apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, isLang, type Dict, type Lang } from "@/lib/i18n/getDict";

/** ord read shape — only the fields the capture form consumes (structural). */
type OrderRow = { id: string; code: string; status: string };

/** org read shape — only the fields the facility select consumes (structural). */
type FacilityRow = { id: string; code: string; name: string | null };

/** Streaming child: the runtime reads (cookies via apiFetch) sit inside the Suspense boundary. */
async function NewShipmentForm({ lang, dict }: { lang: Lang; dict: Dict }) {
  const t = dict.shipment;
  const canCreate = await can("shp.shipment.create");

  let orders: OrderRow[] = [];
  let facilities: FacilityRow[] = [];
  try {
    // Reference data reads (ord.order.read / org.read). R-FE-7: a perm gap or
    // outage degrades (the form still renders); it never blocks on these reads.
    orders = (await apiFetch<OrderRow[]>("/ord/customer-orders?pageSize=100")).data;
    facilities = (await apiFetch<FacilityRow[]>("/org/facilities")).data;
  } catch {
    // Degraded path: empty option lists; the server re-validates customerOrderId.
  }

  if (!canCreate) {
    return (
      <ErrorState
        title={t.states.error}
        body={t.errors.generic}
        icon={<AlertIcon />}
        retryHref={`/${lang}/shipment`}
        retryLabel={t.states.retry}
      />
    );
  }

  // Confirmed orders only — you ship a Confirmed order, never a Draft (R-SHP-2):
  // client-side filter over the order list, the order code as the option label.
  const orderOptions: RefOption[] = orders
    .filter((order) => order.status === "Confirmed")
    .map((order) => ({ id: order.id, label: order.code }))
    .sort((a, b) => a.label.localeCompare(b.label));

  const facilityOptions: RefOption[] = facilities
    .map((facility) => ({
      id: facility.id,
      label: facility.name ? `${facility.code} · ${facility.name}` : facility.code,
    }))
    .sort((a, b) => a.label.localeCompare(b.label));

  return <CreateShipmentPanel lang={lang} dict={dict} orders={orderOptions} facilities={facilityOptions} />;
}

export default async function NewShipmentPage({ params }: { params: Promise<{ lang: string }> }) {
  const { lang } = await params;
  if (!isLang(lang)) notFound();
  const dict = getDict(lang);
  const t = dict.shipment;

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
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{t.form.title}</h1>
        <p className="mt-1 text-sm text-sidebar-foreground">{t.form.subtitle}</p>
      </header>
      <Suspense fallback={<ShipmentSkeleton label={t.states.loading} />}>
        <NewShipmentForm lang={lang} dict={dict} />
      </Suspense>
    </div>
  );
}
