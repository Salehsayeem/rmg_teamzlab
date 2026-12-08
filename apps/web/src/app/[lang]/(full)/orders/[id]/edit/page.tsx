import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { AlertIcon, ChevronLeftIcon } from "@/components/icons";
import { ErrorState, OrdersSkeleton, type OrderDto } from "@/components/orders/OrderStates";
import { OrderForm, type BuyerOption, type OrderFormInitial, type VersionOption } from "@/components/orders/OrderForm";
import { updateOrder } from "@/lib/actions/orders";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";
import type { BuyerDto } from "@/components/buyers/BuyerStates";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** pdm.style read shape — only the fields the version options consume (structural). */
type StyleRow = {
  id: string;
  code: string;
  versions: { id: string; version: number; status: string; variants: { colorCode: string; sizeCode: string }[] }[];
};

// Mirrors the detail page: the id read is runtime access, so the route renders blocking.
export const instant = false;

/** Streaming child: fetch + perm reads sit inside the Suspense boundary (cacheComponents). */
async function OrderEdit({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang: langName, id } = await params;
  if (!GUID.test(id)) notFound();
  const lang = langName as Lang;
  const dict = getDict(lang);
  const t = dict.orders;

  if (!(await can("ord.order.edit"))) {
    return (
      <p role="alert" className="rounded-lg border border-border bg-card p-6 text-sm">
        {t.errors.generic}
      </p>
    );
  }

  let order: OrderDto | undefined;
  let buyers: BuyerDto[] = [];
  let styles: StyleRow[] = [];
  let failed = false;
  try {
    order = (await apiFetch<OrderDto>(`/ord/customer-orders/${id}`)).data;
    [buyers, styles] = await Promise.all([
      apiFetch<BuyerDto[]>("/ord/buyers?pageSize=100").then((r) => r.data),
      apiFetch<StyleRow[]>("/pdm/styles").then((r) => r.data),
    ]);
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
        retryHref={`/${lang}/orders/${id}/edit`}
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

  const buyersOptions: BuyerOption[] = buyers.map((buyer) => ({
    id: buyer.id,
    label: `${buyer.code} — ${buyer.name}`,
    currency: buyer.currency,
  }));
  const versionOptions: VersionOption[] = styles
    .flatMap((style) =>
      style.versions
        .filter((version) => version.status === "Approved")
        .map((version) => ({
          id: version.id,
          label: `${style.code} · v${version.version}`,
          colors: [...new Set(version.variants.map((variant) => variant.colorCode))],
          sizes: [...new Set(version.variants.map((variant) => variant.sizeCode))],
          cells: version.variants.map((variant) => `${variant.colorCode}|${variant.sizeCode}`),
        })),
    )
    .sort((a, b) => a.label.localeCompare(b.label));

  const initial: OrderFormInitial = {
    code: order.code,
    buyerId: order.buyerId,
    buyerPo: order.buyerPo,
    currency: order.currency,
    orderDate: order.orderDate,
    revision: order.revision,
    lines: order.lines.map((line) => ({
      styleVersionId: line.styleVersionId,
      price: String(line.price),
      qtys: Object.fromEntries(line.sizes.map((size) => [`${size.colorCode}|${size.sizeCode}`, String(size.qty)])),
      schedules: line.schedules.map((schedule) => ({ shipDate: schedule.shipDate, qty: String(schedule.qty) })),
    })),
  };

  return (
    <div className="flex flex-col gap-6">
      <div>
        <Link
          href={`/${lang}/orders/${id}`}
          className="inline-flex h-10 items-center gap-1.5 rounded-lg text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          <ChevronLeftIcon />
          {t.detail.back}
        </Link>
      </div>
      <header>
        <h1 className="text-xl font-semibold tracking-tight">{t.form.editTitle}</h1>
      </header>
      <OrderForm
        lang={lang}
        dict={dict}
        buyers={buyersOptions}
        versions={versionOptions}
        defaultDate={new Date().toISOString().slice(0, 10)}
        action={updateOrder.bind(null, lang, id)}
        initial={initial}
        submitLabel={t.form.update}
        cancelHref={`/${lang}/orders/${id}`}
      />
    </div>
  );
}

export default async function OrderEditPage({ params }: { params: Promise<{ lang: string; id: string }> }) {
  const { lang } = await params;
  return (
    <Suspense fallback={<OrdersSkeleton label={getDict(lang as Lang).orders.states.loading} />}>
      <OrderEdit params={params} />
    </Suspense>
  );
}
