"use client";

import { useEffect, useRef, useState } from "react";
import { AlertIcon, InboxIcon } from "@/components/icons";
import { PackListEditor } from "@/components/shipment/PackListEditor";
import { EmptyState } from "@/components/shipment/ShipmentStates";
import type { Dict, Lang } from "@/lib/i18n/getDict";
import type { ShipmentPackListDto } from "@/lib/shipment";

const GHOST =
  "flex h-10 items-center gap-2 rounded-lg border border-border px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

/**
 * Pack list card of the shipment detail page (plan ruling R-SHP-1): what the cartons of
 * the consignment hold, one row per packed order-line size.
 * - Read view (every status): the saved lines with a totals row. An empty list states
 *   that the list is optional — a totals-only consignment stays dispatchable.
 * - Editor: Draft shipments only, and only for callers holding shp.shipment.edit
 *   (computed in the page, passed down like the other actions).
 * - Reconciliation note: on a Draft shipment whose lines do not add up to the
 *   consignment's carton count, one sentence names both numbers — dispatch refuses
 *   until they match (PACK_LIST_CARTON_MISMATCH).
 */
export function PackListCard({
  lang,
  dict,
  shipmentId,
  cartons,
  packList,
  canEdit,
}: {
  lang: Lang;
  dict: Dict;
  shipmentId: string;
  /** The consignment's carton count — the total the pack list has to add up to. */
  cartons: number;
  /** Undefined when the read failed: the card then says so and the rest of the page stands. */
  packList?: ShipmentPackListDto;
  canEdit: boolean;
}) {
  const t = dict.shipment.pack;
  // The editor belongs to the revision it was opened at. A successful save comes back as
  // this page at a new revision, and that alone closes the editor — nothing depends on
  // the navigation remounting the card. A refused save changes no revision, so the rows
  // stay exactly as entered.
  const [openedAt, setOpenedAt] = useState<number | null>(null);
  const editing = openedAt !== null && packList?.revision === openedAt;
  // Whenever the editor closes under the user — cancel, or a save that came back — focus
  // returns to the toggle: the two are mutually exclusive branches, so the ref is null
  // while the editor is open and is set again by the commit that closes it.
  const editButtonRef = useRef<HTMLButtonElement>(null);
  const wasEditing = useRef(false);
  useEffect(() => {
    if (editing) {
      wasEditing.current = true;
      return;
    }
    if (!wasEditing.current) return;
    wasEditing.current = false;
    editButtonRef.current?.focus();
  }, [editing]);

  const lines = packList?.lines;
  const isDraft = packList?.status === "Draft";
  const lineLabel = (orderLineId: string) => {
    const option = packList?.options.find((candidate) => candidate.orderLineId === orderLineId);
    return option ? `${option.orderLineNo} · ${option.styleCode}` : orderLineId; // raw id on degrade (R-FE-7)
  };
  const totalCartons = lines?.reduce((sum, line) => sum + line.cartons, 0) ?? 0;
  const totalQty = lines?.reduce((sum, line) => sum + line.qty, 0) ?? 0;

  return (
    <section aria-labelledby="pack-list-title" className="rounded-lg border border-border bg-card p-6">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 id="pack-list-title" className="text-base font-semibold">{t.title}</h2>
        {!editing && canEdit && isDraft && packList && (
          <button
            type="button"
            ref={editButtonRef}
            onClick={() => setOpenedAt(packList.revision)}
            className={GHOST}
          >
            {lines?.length ? t.edit : t.add}
          </button>
        )}
      </div>

      {!packList && <p className="mt-4 text-sm text-sidebar-foreground">{t.loadError}</p>}

      {packList && editing && (
        <PackListEditor
          lang={lang}
          dict={dict}
          shipmentId={shipmentId}
          revision={packList.revision}
          cartons={cartons}
          lines={packList.lines}
          options={packList.options}
          onCancel={() => setOpenedAt(null)}
        />
      )}

      {packList && !editing && lines?.length === 0 && (
        <div className="mt-2">
          <EmptyState title={t.emptyTitle} body={t.emptyBody} icon={<InboxIcon />} />
        </div>
      )}

      {packList && !editing && lines && lines.length > 0 && (
        <>
          <div className="mt-4 overflow-x-auto">
            <table className="w-full min-w-[560px] border-collapse text-sm">
              <thead>
                <tr className="border-b border-border">
                  <th scope="col" className="px-2 py-2 text-start text-xs font-medium text-sidebar-foreground">
                    {t.table.line}
                  </th>
                  <th scope="col" className="px-2 py-2 text-start text-xs font-medium text-sidebar-foreground">
                    {t.table.colorSize}
                  </th>
                  <th scope="col" className="px-2 py-2 text-end text-xs font-medium text-sidebar-foreground">
                    {t.table.cartons}
                  </th>
                  <th scope="col" className="px-2 py-2 text-end text-xs font-medium text-sidebar-foreground">
                    {t.table.unitsPerCarton}
                  </th>
                  <th scope="col" className="px-2 py-2 text-end text-xs font-medium text-sidebar-foreground">
                    {t.table.qty}
                  </th>
                </tr>
              </thead>
              <tbody>
                {lines.map((line) => (
                  <tr key={line.id} className="border-b border-border last:border-b-0">
                    <td dir="auto" className="px-2 py-2 text-sm font-medium">{lineLabel(line.orderLineId)}</td>
                    <td dir="auto" className="px-2 py-2 text-sm font-medium">
                      {line.colorCode} / {line.sizeCode}
                    </td>
                    <td className="px-2 py-2 text-end tabular-nums">{line.cartons}</td>
                    <td className="px-2 py-2 text-end tabular-nums">{line.unitsPerCarton}</td>
                    <td className="px-2 py-2 text-end font-medium tabular-nums">{line.qty}</td>
                  </tr>
                ))}
              </tbody>
              <tfoot>
                <tr className="border-t border-border font-medium">
                  <th scope="row" colSpan={2} className="px-2 py-2 text-start">
                    {t.total}
                  </th>
                  <td className="px-2 py-2 text-end tabular-nums">{totalCartons}</td>
                  <td className="px-2 py-2" />
                  <td className="px-2 py-2 text-end tabular-nums">{totalQty}</td>
                </tr>
              </tfoot>
            </table>
          </div>
          {isDraft && totalCartons !== cartons && (
            <div className="mt-4 flex gap-3 rounded-lg bg-lightwarning p-4">
              <span aria-hidden="true" className="mt-0.5 text-warning">
                <AlertIcon />
              </span>
              <p className="min-w-0 text-sm font-medium">
                {t.mismatch.replace("{packed}", String(totalCartons)).replace("{cartons}", String(cartons))}
              </p>
            </div>
          )}
        </>
      )}
    </section>
  );
}
