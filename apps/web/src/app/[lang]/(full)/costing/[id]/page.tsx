import { Suspense } from "react";
import Link from "next/link";
import { notFound } from "next/navigation";
import { AlertIcon, ChevronLeftIcon } from "@/components/icons";
import { CostingActions } from "@/components/costing/CostingActions";
import {
  CostingSkeleton,
  CostingStatusBadge,
  ErrorState,
  type CostSheetDto,
} from "@/components/costing/CostingStates";
import { ApiError, apiFetch } from "@/lib/api";
import { formatLineMoney, formatMoney, formatPct, formatQty, formatTotalMoney } from "@/lib/costing";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

// A localized static shell is impossible here: the skeleton label needs `lang`,
// but the [id] segment is not enumerable, so awaiting params outside Suspense is
// itself the runtime access. instant=false opts out of shell prerendering —
// the route renders blocking instead (documented escape hatch, BOM page pattern).
export const instant = false;

/** pdm read shapes — only the fields the detail labels consume (structural). */
type StyleRow = {
  id: string;
  code: string;
  versions: { id: string; version: number; status: string }[];
};
type MaterialRow = { id: string; name: string };

const HEAD_ORDER = ["Material", "Labor", "Other"] as const;

/** Streaming child: fetch + perm reads sit inside the Suspense boundary (cacheComponents). */
async function CostingDetail({ params }: { params: Promise<{ lang: string; id: string }> }) {
  // The `id` read is the runtime access — it must stay inside this boundary
  // (`lang` alone is enumerable at build; `id` only exists at request time).
  const { lang: langName, id } = await params;
  if (!GUID.test(id)) notFound();
  const lang = langName as Lang;
  const dict = getDict(lang);
  const t = dict.costing;

  const canSubmit = await can("cst.costing.edit");
  const canApprove = await can("cst.costing.approve");

  let sheet: CostSheetDto | undefined;
  let failed = false;
  try {
    sheet = (await apiFetch<CostSheetDto>(`/cst/cost-sheets/${id}`)).data;
  } catch (e) {
    // 404 -> the not-found UI; any other failure (network, 5xx) -> the error state.
    // The prerender abort cannot land here: params and cookies (can()) are read before the try.
    if (e instanceof ApiError && e.status === 404) notFound();
    failed = true;
  }

  if (failed || !sheet) {
    return (
      <ErrorState
        title={t.states.error}
        body={t.states.errorBody}
        icon={<AlertIcon />}
        retryHref={`/${lang}/costing/${id}`}
        retryLabel={t.states.retry}
      />
    );
  }

  // Display labels only — failures degrade to the raw ids (a user with cst.costing.read
  // but no pdm.*.read still gets the full sheet).
  let versionLabel = sheet.styleVersionId;
  const materialNames: Record<string, string> = {};
  try {
    const styles = (await apiFetch<StyleRow[]>("/pdm/styles")).data;
    for (const style of styles) {
      for (const version of style.versions) {
        if (version.id === sheet.styleVersionId) {
          versionLabel = `${style.code} · v${version.version}`;
        }
      }
    }
    const materials = (await apiFetch<MaterialRow[]>("/pdm/materials")).data;
    for (const material of materials) {
      materialNames[material.id] = material.name;
    }
  } catch {
    // keep the raw ids
  }

  const totals = sheet.totals;

  return (
    <div className="flex flex-col gap-6">
      <div>
        <Link
          href={`/${lang}/costing`}
          className="inline-flex h-10 items-center gap-1.5 rounded-lg text-sm font-medium text-sidebar-foreground transition-colors hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        >
          <ChevronLeftIcon />
          {t.detail.back}
        </Link>
      </div>
      <header className="flex flex-wrap items-center justify-between gap-2">
        <div>
          <h1 className="text-xl font-semibold tracking-tight">{sheet.code}</h1>
          <p dir="auto" className="mt-1 text-sm text-sidebar-foreground">{versionLabel}</p>
        </div>
        <CostingStatusBadge status={sheet.status} dict={dict} />
      </header>
      <section className="rounded-lg border border-border bg-card p-6">
        <dl className="grid grid-cols-1 gap-x-8 gap-y-4 sm:grid-cols-2 xl:grid-cols-3">
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.code}</dt>
            <dd className="mt-0.5 font-medium">{sheet.code}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.styleVersion}</dt>
            <dd dir="auto" className="mt-0.5 font-medium">{versionLabel}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.currency}</dt>
            <dd className="mt-0.5 font-medium">{sheet.currency}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.quotedPrice}</dt>
            <dd className="mt-0.5 font-medium">{formatMoney(sheet.quotedPrice, sheet.currency)}</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.overheadPct}</dt>
            <dd className="mt-0.5 font-medium">{formatPct(sheet.overheadPct)}%</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.commissionPct}</dt>
            <dd className="mt-0.5 font-medium">{formatPct(sheet.commissionPct)}%</dd>
          </div>
          <div>
            <dt className="text-sm text-sidebar-foreground">{t.detail.fields.revision}</dt>
            <dd className="mt-0.5 font-medium">{sheet.revision}</dd>
          </div>
        </dl>
      </section>
      {sheet.lines.length === 0 ? (
        <section className="rounded-lg border border-border bg-card p-6">
          <h2 className="text-base font-semibold">{t.detail.lines}</h2>
          <p className="mt-3 text-sm text-sidebar-foreground">{t.detail.noLines}</p>
        </section>
      ) : (
        HEAD_ORDER.map((head) => {
          const groupLines = sheet.lines.filter((line) => line.costHead === head);
          if (groupLines.length === 0) return null;
          return (
            <section key={head} aria-labelledby={`costing-head-${head}`} className="rounded-lg border border-border bg-card p-6">
              <h2 id={`costing-head-${head}`} className="text-base font-semibold">
                {t.heads[head.toLowerCase() as keyof typeof t.heads]}
              </h2>
              {/* tabular-nums: 4-dp rates and amounts sit in columns and are compared down them. */}
              <div className="mt-4 overflow-x-auto">
                <table className="w-full min-w-[420px] border-collapse text-sm tabular-nums">
                  <thead>
                    <tr className="border-b border-border">
                      {/* Every head leads with what the line is: its material, or its description. */}
                      <th scope="col" className="px-2 py-2 text-start text-xs font-medium text-sidebar-foreground">
                        {head === "Material" ? t.form.material : t.detail.description}
                      </th>
                      {head === "Labor" && (
                        <th scope="col" className="px-2 py-2 text-end text-xs font-medium text-sidebar-foreground">
                          {t.detail.samMinutes}
                        </th>
                      )}
                      {head !== "Labor" && (
                        <th scope="col" className="px-2 py-2 text-end text-xs font-medium text-sidebar-foreground">
                          {t.detail.qty}
                        </th>
                      )}
                      {head === "Material" && (
                        <th scope="col" className="px-2 py-2 text-start text-xs font-medium text-sidebar-foreground">
                          {t.detail.uom}
                        </th>
                      )}
                      <th scope="col" className="px-2 py-2 text-end text-xs font-medium text-sidebar-foreground">
                        {t.detail.rate}
                      </th>
                      <th scope="col" className="px-2 py-2 text-end text-xs font-medium text-sidebar-foreground">
                        {t.detail.amount}
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    {groupLines.map((line) => (
                      <tr key={line.id} className="border-b border-border last:border-b-0">
                        {head === "Material" ? (
                          <td dir="auto" className="px-2 py-2 font-medium">
                            {line.materialId
                              ? (materialNames[line.materialId] ?? line.materialId)
                              : (line.description ?? "—")}
                          </td>
                        ) : (
                          // Labor and Other lines are named by their description.
                          <td dir="auto" className="px-2 py-2 font-medium">
                            {line.description ?? "—"}
                          </td>
                        )}
                        {head === "Labor" && (
                          <td className="px-2 py-2 text-end text-sidebar-foreground">
                            {formatQty(line.samMinutes ?? 0)}
                          </td>
                        )}
                        {head !== "Labor" && (
                          <td className="px-2 py-2 text-end text-sidebar-foreground">{formatQty(line.qty ?? 0)}</td>
                        )}
                        {head === "Material" && (
                          <td className="px-2 py-2 text-sidebar-foreground">{line.uomCode}</td>
                        )}
                        {/* Stored precision: a line's rate and amount are 4-dp values. */}
                        <td className="px-2 py-2 text-end text-sidebar-foreground">
                          {formatLineMoney(line.rate)}
                        </td>
                        <td className="px-2 py-2 text-end font-medium">
                          {formatLineMoney(line.amount, sheet.currency)}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </section>
          );
        })
      )}
      <section aria-labelledby="costing-totals-title" className="rounded-lg border border-border bg-card p-6">
        <h2 id="costing-totals-title" className="text-base font-semibold">{t.detail.totalsTitle}</h2>
        {/* Exact totals: approve compares these decimals against the quote, so they are
            never rounded for display. Only the 2-dp quote keeps the 2-dp money format. */}
        <dl className="mt-4 grid grid-cols-2 gap-x-8 gap-y-3 text-sm tabular-nums sm:grid-cols-3 xl:grid-cols-6">
          <div>
            <dt className="text-sidebar-foreground">{t.detail.totals.directCost}</dt>
            <dd className="mt-0.5 font-medium">{formatTotalMoney(totals.directCost, sheet.currency)}</dd>
          </div>
          <div>
            <dt className="text-sidebar-foreground">{t.detail.totals.overhead}</dt>
            <dd className="mt-0.5 font-medium">{formatTotalMoney(totals.overheadAmount, sheet.currency)}</dd>
          </div>
          <div>
            <dt className="text-sidebar-foreground">{t.detail.totals.commission}</dt>
            <dd className="mt-0.5 font-medium">{formatTotalMoney(totals.commissionAmount, sheet.currency)}</dd>
          </div>
          <div>
            <dt className="text-sidebar-foreground">{t.detail.totals.totalCost}</dt>
            <dd className="mt-0.5 font-medium">{formatTotalMoney(totals.totalCost, sheet.currency)}</dd>
          </div>
          <div>
            <dt className="text-sidebar-foreground">{t.detail.totals.quotedPrice}</dt>
            <dd className="mt-0.5 font-medium">{formatMoney(totals.quotedPrice, sheet.currency)}</dd>
          </div>
          <div>
            <dt className="text-sidebar-foreground">{t.detail.totals.margin}</dt>
            <dd className="mt-0.5 font-medium">{formatTotalMoney(totals.marginAmount, sheet.currency)}</dd>
          </div>
        </dl>
        <p className="mt-3 text-sm text-sidebar-foreground">
          {t.detail.totals.marginPct}: {totals.marginPct === null ? "—" : `${formatPct(totals.marginPct)}%`}
        </p>
      </section>
      <CostingActions
        lang={lang}
        dict={dict}
        sheetId={sheet.id}
        status={sheet.status}
        revision={sheet.revision}
        canSubmit={canSubmit}
        canApprove={canApprove}
      />
    </div>
  );
}

export default async function CostingDetailPage({ params }: { params: Promise<{ lang: string; id: string }> }) {
  // Only `lang` is read here so the per-language static shell can prerender; the
  // [id] value is runtime data and is consumed inside the Suspense boundary below.
  const { lang } = await params;
  return (
    <Suspense fallback={<CostingSkeleton label={getDict(lang as Lang).costing.states.loading} />}>
      <CostingDetail params={params} />
    </Suspense>
  );
}
