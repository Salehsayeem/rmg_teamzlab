import { Fragment } from "react";
import { AlertIcon } from "@/components/icons";
import { ErrorState } from "@/components/production/ProductionStates";
import { formatQty } from "@/lib/costing"; // house qty formatter — documented reuse (plan Task 7)
import { requiredTotalsByUom, type ProductionBomDto, type ProductionBomLineDto } from "@/lib/production";
import type { Dict, Lang } from "@/lib/i18n/getDict";

export type ProductionBomCardProps = {
  lang: Lang;
  dict: Dict;
  orderId: string;
  /** GET /eng/production-orders/{id}/bom; undefined when that read failed — the card then shows its retry state. */
  bom?: ProductionBomDto;
};

const HEAD = "px-2 py-2 text-xs font-medium text-sidebar-foreground";
const FIGURE = "px-2 py-2 text-end text-sidebar-foreground tabular-nums";
// The two columns the list can do without on a phone. Below `sm` they would push the table into a
// sideways scroll that takes Required — the figure the floor works from — off the screen.
const WIDE_ONLY = "hidden sm:table-cell";

/** One row per material line: the code identifies it, the name describes it. */
function MaterialRows({ lines }: { lines: ProductionBomLineDto[] }) {
  return lines.map((line) => (
    <tr key={line.lineNo} className="border-b border-border last:border-b-0">
      <td className="wrap-anywhere px-2 py-2">
        <span dir="auto" translate="no" className="block font-medium">{line.materialCode}</span>
        <span dir="auto" className="block text-sidebar-foreground">{line.materialName}</span>
      </td>
      <td className="px-2 py-2 text-sidebar-foreground">
        <span dir="auto" translate="no">{line.uomCode}</span>
      </td>
      <td className={`${FIGURE} ${WIDE_ONLY}`}>{formatQty(line.qtyPerUnit)}</td>
      <td className={`${FIGURE} ${WIDE_ONLY}`}>{formatQty(line.wastePct)}%</td>
      <td className="px-2 py-2 text-end font-medium tabular-nums">{formatQty(line.requiredQty)}</td>
    </tr>
  ));
}

/**
 * Material list of a production order (R-ENG-1), by the read's `source`:
 * - Snapshot — a Released order: the lines the release captured, frozen with it.
 * - Preview — a Draft order: the style version's released BOM at the planned quantity, i.e. what
 *   release will capture, with one note saying so.
 * - None — no lines: a Draft order whose version has no released BOM (release is blocked until it
 *   has one — said here as a warning), or a Released order that predates snapshots.
 * A failed read shows the card's own retry state; the rest of the page is not its business.
 */
export function ProductionBomCard({ lang, dict, orderId, bom }: ProductionBomCardProps) {
  const t = dict.production;

  if (!bom) {
    return (
      <section aria-labelledby="production-bom-title" className="rounded-lg border border-border bg-card p-6">
        <h2 id="production-bom-title" className="text-base font-semibold">{t.bom.title}</h2>
        <ErrorState
          title={t.states.error}
          body={t.bom.errorBody}
          icon={<AlertIcon />}
          retryHref={`/${lang}/production/${orderId}`}
          retryLabel={t.states.retry}
        />
      </section>
    );
  }

  const lines = bom.lines;
  const noLines = lines.length === 0;
  const blocked = noLines && bom.orderStatus === "Draft";
  // Required quantities are per UOM: kilograms and pieces never add up. The figures keep their
  // first-appearance order, and each carries its unit because the rows' units differ.
  const totals = requiredTotalsByUom(lines);

  return (
    <section aria-labelledby="production-bom-title" className="rounded-lg border border-border bg-card p-6">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h2 id="production-bom-title" className="text-base font-semibold">{t.bom.title}</h2>
        {!noLines && (
          <p className="min-w-0 text-sm text-sidebar-foreground">
            {t.bom.forPlannedQty.replace("{qty}", formatQty(bom.plannedQty))}
          </p>
        )}
      </div>

      {blocked ? (
        <div className="mt-4 flex gap-3 rounded-lg bg-lightwarning p-4">
          <span aria-hidden="true" className="mt-0.5 text-warning">
            <AlertIcon />
          </span>
          <p className="min-w-0 text-sm font-medium">{t.bom.blockedNote}</p>
        </div>
      ) : noLines ? (
        <p className="mt-4 text-sm text-sidebar-foreground">{t.bom.noneNote}</p>
      ) : (
        <>
          <div className="mt-4 overflow-x-auto">
            <table className="w-full border-collapse text-sm sm:min-w-[560px]">
              <thead>
                <tr className="border-b border-border">
                  <th scope="col" className={`${HEAD} w-full text-start`}>
                    {t.bom.table.material}
                  </th>
                  <th scope="col" className={`${HEAD} text-start`}>
                    {t.bom.table.uom}
                  </th>
                  <th scope="col" className={`${HEAD} text-end ${WIDE_ONLY}`}>
                    {t.bom.table.qty}
                  </th>
                  <th scope="col" className={`${HEAD} text-end ${WIDE_ONLY}`}>
                    {t.bom.table.waste}
                  </th>
                  <th scope="col" className={`${HEAD} text-end`}>
                    {t.bom.table.required}
                  </th>
                </tr>
              </thead>
              <tbody>
                <MaterialRows lines={lines} />
              </tbody>
              <tfoot>
                <tr className="border-t border-border">
                  <th scope="row" className="px-2 py-2 text-start font-medium">{t.bom.total}</th>
                  <td className="px-2 py-2" />
                  <td className={`${WIDE_ONLY} px-2 py-2`} />
                  <td className={`${WIDE_ONLY} px-2 py-2`} />
                  <td className="px-2 py-2 text-end font-medium tabular-nums">
                    {totals.map((total, index) => (
                      // A figure stays with its unit when the cell is narrow; the line breaks after the dot.
                      <Fragment key={total.uomCode}>
                        {index > 0 && " "}
                        <span className="whitespace-nowrap">
                          {formatQty(total.requiredQty)} {total.uomCode}
                          {index < totals.length - 1 && " ·"}
                        </span>
                      </Fragment>
                    ))}
                  </td>
                </tr>
              </tfoot>
            </table>
          </div>
          {bom.source === "Preview" && (
            <p className="mt-3 text-sm text-sidebar-foreground">{t.bom.previewNote}</p>
          )}
        </>
      )}
    </section>
  );
}
