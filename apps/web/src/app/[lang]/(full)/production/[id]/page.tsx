import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { AlertIcon, ChevronLeftIcon } from "@/components/icons";
import { ProductionActions } from "@/components/production/ProductionActions";
import { ProductionBomCard } from "@/components/production/ProductionBomCard";
import {
  ProductionSkeleton,
  ProductionStatusBadge,
  ErrorState,
  type ProductionOrderDto,
} from "@/components/production/ProductionStates";
import { ApiError, apiFetch } from "@/lib/api";
import { formatQty } from "@/lib/costing"; // house qty formatter — documented reuse (plan Task 7)
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";
import type { ProductionBomDto } from "@/lib/production";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

// A localized static shell is impossible here: the skeleton label needs `lang`,
// but the [id] segment is not enumerable, so awaiting params outside Suspense is
// itself the runtime access. instant=false opts out of shell prerendering —
// the route renders blocking instead (documented escape hatch, BOM page pattern).
export const instant = false;

/** pdm read shape — only the fields the detail labels consume (structural). */
type StyleRow = {
  id: string;
  code: string;
  versions: { id: string; version: number; status: string }[];
};

/** org read shape — only the fields the detail labels consume (structural). */
type FacilityRow = {
  id: string;
  code: string;
  name: string;
};

/** Streaming child: fetch + perm reads sit inside the Suspense boundary (cacheComponents). */
async function ProductionDetail({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang: langName, id } = await params;
  if (!GUID.test(id)) notFound();
  const lang = langName as Lang;
  const dict = getDict(lang);
  const t = dict.production;

  const canRelease = await can("eng.order.release");
  const canEdit = await can("eng.order.edit");

  let order: ProductionOrderDto | undefined;
  let failed = false;
  try {
    order = (await apiFetch<ProductionOrderDto>(`/eng/production-orders/${id}`)).data;
  } catch (e) {
    // 404 -> the not-found UI; any other failure (network, 5xx) -> the error state.
    // The prerender abort cannot land here: params and cookies (can()) are read before the try.
    if (e instanceof ApiError && e.status === 404) notFound();
    failed = true;
  }

  if (failed || !order) {
    return (
      <ErrorState
        title={t.states.error}
        body={t.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/production/${id}`}
        retryLabel={t.states.retry}
      />
    );
  }

  // Display labels only — failure degrades to the raw ids (R-FE-7): a user with
  // eng.order.read but no pdm.style.read / org.read still gets the full order.
  let versionLabel = order.styleVersionId;
  try {
    const styles = (await apiFetch<StyleRow[]>("/pdm/styles")).data;
    for (const style of styles) {
      for (const version of style.versions) {
        if (version.id === order.styleVersionId) {
          versionLabel = `${style.code} · v${version.version}`;
        }
      }
    }
  } catch {
    // keep the raw id
  }

  let facilityLabel = order.facilityId ?? "—";
  if (order.facilityId) {
    try {
      const facilities = (await apiFetch<FacilityRow[]>("/org/facilities")).data;
      for (const facility of facilities) {
        if (facility.id === order.facilityId) {
          facilityLabel = facility.code ? `${facility.code} · ${facility.name}` : facility.name;
        }
      }
    } catch {
      // keep the raw id
    }
  }

  // House style: raw UTC strings truncated to the minute (list + audit precedent).
  const ts = (value: string | null) => (value ? value.slice(0, 16).replace("T", " ") : "—");

  // The order's material list is a second read on the same record. Its failure must not take the
  // order down with it: the card renders its own retry state and the rest of the page stands.
  let bom: ProductionBomDto | undefined;
  try {
    bom = (await apiFetch<ProductionBomDto>(`/eng/production-orders/${id}/bom`)).data;
  } catch {
    // the card shows its retry state
  }

  return (
    <div className="flex flex-col gap-6">
      <div>
        <Link
          href={`/${lang}/production`}
          className="inline-flex h-10 items-center gap-1.5 rounded-lg text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          <ChevronLeftIcon />
          {t.detail.back}
        </Link>
      </div>
      <header className="flex flex-wrap items-center justify-between gap-2">
        <div>
          <h1 className="text-xl font-semibold tracking-tight">{order.code}</h1>
          <p dir="auto" className="mt-1 text-sm text-sidebar-foreground">{versionLabel}</p>
        </div>
        <div className="flex items-center gap-2">
          {order.status === "Draft" && canEdit && (
            <Link
              href={`/${lang}/production/${id}/edit`}
              className="flex h-10 items-center rounded-lg border border-border px-4 text-sm font-medium transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
            >
              {t.detail.edit}
            </Link>
          )}
          <ProductionStatusBadge status={order.status} dict={dict} />
        </div>
      </header>
      <section className="rounded-lg border border-border bg-card p-6">
        <h2 className="text-base font-semibold">{t.detail.facts}</h2>
        <dl className="mt-4 grid grid-cols-1 gap-x-8 gap-y-4 sm:grid-cols-2 xl:grid-cols-3">
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.code}</dt>
            <dd className="mt-0.5 font-medium">{order.code}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.styleVersion}</dt>
            <dd dir="auto" className="mt-0.5 font-medium">{versionLabel}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.facility}</dt>
            <dd dir="auto" className="mt-0.5 font-medium">{facilityLabel}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.plannedQty}</dt>
            <dd className="mt-0.5 font-medium">{formatQty(order.plannedQty)}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.orderDate}</dt>
            <dd className="mt-0.5 font-medium">{order.orderDate}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.dueDate}</dt>
            <dd className="mt-0.5 font-medium">{order.dueDate}</dd>
          </div>
          {order.releasedAtUtc && (
            <div>
              <dt className="text-sm text-sidebar-foreground">{t.detail.fields.released}</dt>
              <dd className="mt-0.5 font-medium">{ts(order.releasedAtUtc)}</dd>
            </div>
          )}
        </dl>
      </section>
      {/* Before the release decision: what a release will capture is the thing to read first. */}
      <ProductionBomCard lang={lang} dict={dict} orderId={order.id} bom={bom} />
      <ProductionActions
        lang={lang}
        dict={dict}
        orderId={order.id}
        status={order.status}
        canRelease={canRelease}
      />
    </div>
  );
}

export default async function ProductionDetailPage({ params }: { params: Promise<{ lang: string; id: string }> }) {
  // Only `lang` is read here so the per-language static shell can prerender; the
  // [id] value is runtime data and is consumed inside the Suspense boundary below.
  const { lang } = await params;
  return (
    <Suspense fallback={<ProductionSkeleton label={getDict(lang as Lang).production.states.loading} />}>
      <ProductionDetail params={params} />
    </Suspense>
  );
}
