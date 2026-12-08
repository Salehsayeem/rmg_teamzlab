import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { AlertIcon, ChevronLeftIcon } from "@/components/icons";
import {
  ProductionSkeleton,
  ErrorState,
  type ProductionOrderDto,
} from "@/components/production/ProductionStates";
import { CreateOrderPanel, type Option } from "@/components/production/CreateOrderPanel";
import { updateProductionOrder } from "@/lib/actions/production";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

// Mirrors the detail page: the id read is runtime access, so the route renders blocking.
export const instant = false;

/** pdm read shape — only the fields the edit form consumes (structural). */
type StyleRow = {
  id: string;
  code: string;
  versions: { id: string; version: number; status: string }[];
};

/** org read shape — only the fields the facility select consumes (structural). */
type FacilityRow = {
  id: string;
  code: string;
  name: string;
};

/** Streaming child: fetch + perm reads sit inside the Suspense boundary (cacheComponents). */
async function ProductionEdit({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang: langName, id } = await params;
  if (!GUID.test(id)) notFound();
  const lang = langName as Lang;
  const dict = getDict(lang);
  const t = dict.production;

  if (!(await can("eng.order.edit"))) {
    return (
      <p role="alert" className="rounded-lg border border-border bg-card p-6 text-sm">
        {t.errors.generic}
      </p>
    );
  }

  let order: ProductionOrderDto | undefined;
  let versions: Option[] = [];
  let facilities: Option[] = [];
  let failed = false;
  try {
    order = (await apiFetch<ProductionOrderDto>(`/eng/production-orders/${id}`)).data;
    const styles = (await apiFetch<StyleRow[]>("/pdm/styles")).data;
    versions = styles
      .flatMap((style) =>
        style.versions
          .filter((version) => version.status === "Approved")
          .map((version) => ({ id: version.id, label: `${style.code} · v${version.version}` })),
      )
      .sort((a, b) => a.label.localeCompare(b.label));
    const facilityRows = (await apiFetch<FacilityRow[]>("/org/facilities")).data;
    facilities = facilityRows
      .map((facility) => ({
        id: facility.id,
        label: facility.code ? `${facility.code} · ${facility.name}` : facility.name || facility.id,
      }))
      .sort((a, b) => a.label.localeCompare(b.label));
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) notFound();
    failed = true;
  }

  if (failed || !order) {
    return (
      <ErrorState
        title={t.states.error}
        body={t.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/production/${id}/edit`}
        retryLabel={t.states.retry}
      />
    );
  }

  if (order.status !== "Draft") {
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
          href={`/${lang}/production/${id}`}
          className="inline-flex h-10 items-center gap-1.5 rounded-lg text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          <ChevronLeftIcon />
          {t.detail.back}
        </Link>
      </div>
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{t.form.editTitle}</h1>
      </header>
      <CreateOrderPanel
        lang={lang}
        dict={dict}
        versions={versions}
        facilities={facilities}
        action={updateProductionOrder.bind(null, lang, id)}
        initial={{
          styleVersionId: order.styleVersionId,
          facilityId: order.facilityId ?? "",
          plannedQty: String(order.plannedQty),
          orderDate: order.orderDate,
          dueDate: order.dueDate,
          revision: order.revision,
        }}
        submitLabel={t.form.update}
        cancelHref={`/${lang}/production/${id}`}
      />
    </div>
  );
}

export default async function ProductionEditPage({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang } = await params;
  return (
    <Suspense fallback={<ProductionSkeleton label={getDict(lang as Lang).production.states.loading} />}>
      <ProductionEdit params={params} />
    </Suspense>
  );
}
