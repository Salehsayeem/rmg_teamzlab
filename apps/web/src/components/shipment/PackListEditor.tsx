"use client";

import { useActionState, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { AlertIcon, PlusIcon } from "@/components/icons";
import { Combobox } from "@/components/Combobox";
import { updateShipmentPackList, type ShipmentActionState } from "@/lib/actions/shipment";
import {
  packKey,
  packPayload,
  packProblems,
  payloadIndexes,
  rowQty,
  totalCartons,
  totalUnits,
  type PackRow,
} from "@/lib/packList";
import type { Dict, Lang } from "@/lib/i18n/getDict";
import type { ShipmentPackLineDto, ShipmentPackOptionDto } from "@/lib/shipment";

const CONTROL =
  "h-10 w-full rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";
const GHOST =
  "flex h-10 items-center gap-2 rounded-lg border border-border px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";
const PRIMARY =
  "flex h-10 items-center justify-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";
/** One editor row: size + cartons + units per carton + derived quantity + remove. */
const ROW_GRID = "grid grid-cols-1 gap-3 py-4 sm:grid-cols-[minmax(0,1fr)_6rem_7rem_6rem_auto] sm:items-start";

const INITIAL: ShipmentActionState = { status: "idle" };
const blankRow = (): PackRow => ({ key: "", cartons: "", unitsPerCarton: "" });
const rowFieldId = (i: number, field: "size" | "cartons" | "units") => `pack-row-${i}-${field}`;
const rowLabel = (text: string, i: number) => text.replace("{n}", String(i + 1));

type Field = "option" | "cartons" | "units";
/** The fields of a row in reading order — the order a refused save walks to find the first problem. */
const FIELDS: readonly Field[] = ["option", "cartons", "units"];

/**
 * Pack-list editor of a Draft shipment (PackListCard's editing state). Dynamic rows:
 * the order line and size come from the read model's Options through the house
 * Combobox — the page needs no ord.* permission to build the form. Saves the whole
 * list in row order with the revision the card was read at.
 *
 * Form preservation (house rule): the rows live in component state and the page
 * never reloads on a failure, so every row and value survives; only the fields the
 * API (or the client mirror) named are marked, via aria-invalid + aria-describedby.
 * The client mirror (lib/packList) only blocks what is wrong by construction — a
 * row with no size, a size twice, a non-positive number; the open quantity is the
 * server's call, since it depends on data this screen cannot see.
 */
export function PackListEditor({
  lang,
  dict,
  shipmentId,
  revision,
  cartons,
  lines,
  options,
  onCancel,
}: {
  lang: Lang;
  dict: Dict;
  shipmentId: string;
  /** Revision the pack list was read at — the guard the replace sends back. */
  revision: number;
  /** The consignment's carton count. */
  cartons: number;
  lines: ShipmentPackLineDto[];
  options: ShipmentPackOptionDto[];
  onCancel: () => void;
}) {
  const t = dict.shipment.pack;
  const [state, formAction, pending] = useActionState(
    updateShipmentPackList.bind(null, lang, shipmentId),
    INITIAL,
  );
  const [rows, setRows] = useState<PackRow[]>(() =>
    lines.length
      ? lines.map((line) => ({ key: packKey(line), cartons: String(line.cartons), unitsPerCarton: String(line.unitsPerCarton) }))
      : [blankRow()],
  );
  // Client problem messages stay hidden until the first submit attempt (the server
  // is the validator; the mirror only speaks once the user has tried).
  const [attempted, setAttempted] = useState(false);

  // Opening the editor moves focus into it: the first row's size field.
  useEffect(() => {
    document.getElementById(rowFieldId(0, "size"))?.focus();
  }, []);

  const updateRow = (i: number, patch: Partial<PackRow>) =>
    setRows((prev) => prev.map((row, j) => (j === i ? { ...row, ...patch } : row)));

  const addRow = () => {
    setRows((prev) => [...prev, blankRow()]);
    // Focus follows the new row once it is on screen.
    requestAnimationFrame(() => document.getElementById(rowFieldId(rows.length, "size"))?.focus());
  };

  const removeRow = (i: number) => {
    const remaining = rows.filter((_, j) => j !== i);
    setRows(remaining);
    // A removed row takes its focus with it: land on the row that took its place,
    // or on the add button when the last row went.
    requestAnimationFrame(() =>
      document
        .getElementById(remaining.length ? rowFieldId(Math.min(i, remaining.length - 1), "size") : "pack-add-row")
        ?.focus(),
    );
  };

  const choices = options.map((option) => ({
    id: packKey(option),
    label: `${option.orderLineNo} · ${option.styleCode} — ${option.colorCode} / ${option.sizeCode}`,
  }));
  const clientProblems = packProblems(rows, options, t.client);
  // The API keys a row's problems by payload position (`lines[j]…`): `lines[j]` when the row's
  // size as a whole is wrong, `lines[j].cartons` and `lines[j].unitsPerCarton` for its numbers.
  // `sent` maps a displayed row to that position (a blank row is not sent and has none).
  const sent = payloadIndexes(rows);
  const hasRows = sent.some((index) => index !== null);
  const liveCartons = totalCartons(rows);
  const liveUnits = totalUnits(rows);
  const serverProblem = (
    errors: Record<string, string[]> | undefined,
    i: number,
    field: Field,
  ): string | undefined => {
    const j = sent[i];
    const keys =
      field === "option"
        ? [`lines[${j}]`, `lines[${j}].orderLineId`, `lines[${j}].colorCode`, `lines[${j}].sizeCode`]
        : field === "cartons"
          ? [`lines[${j}].cartons`]
          : [`lines[${j}].unitsPerCarton`];
    return keys.map((key) => errors?.[key]?.[0]).find((message) => message !== undefined);
  };
  const problem = (i: number, field: Field): string | undefined =>
    serverProblem(state.fieldErrors, i, field) ??
    (attempted ? clientProblems.find((p) => p.scope === `row${i}` && p.field === field)?.msg : undefined);

  // A refused save moves focus to the first field with a problem: in a list of rows the marked
  // field can sit far above the buttons that were just pressed. One refusal, one move.
  const focusField = (id: string | null) => {
    if (id) requestAnimationFrame(() => document.getElementById(id)?.focus());
  };
  const firstProblem = (has: (i: number, field: Field) => boolean): string | null => {
    for (let i = 0; i < rows.length; i++)
      for (const field of FIELDS) if (has(i, field)) return rowFieldId(i, field === "option" ? "size" : field);
    return null;
  };
  const handledRefusal = useRef<ShipmentActionState | null>(null);
  useEffect(() => {
    if (state.status !== "error" || handledRefusal.current === state) return;
    handledRefusal.current = state;
    focusField(firstProblem((i, field) => serverProblem(state.fieldErrors, i, field) !== undefined));
  });

  return (
    <form
      action={formAction}
      onSubmit={(e) => {
        setAttempted(true);
        // The client mirror blocks the submit; a rule the server judges is left to it.
        if (clientProblems.length > 0) {
          e.preventDefault();
          focusField(firstProblem((i, field) => clientProblems.some((p) => p.scope === `row${i}` && p.field === field)));
        }
      }}
      className="mt-4 flex flex-col gap-4"
      noValidate
    >
      <input type="hidden" name="payload" value={JSON.stringify({ lines: packPayload(rows, options) })} />
      <input type="hidden" name="expectedRevision" value={revision} />

      {state.status !== "idle" && state.message && (
        <div role="alert" className="flex gap-3 rounded-lg bg-lighterror p-4">
          <span aria-hidden="true" className="mt-0.5 text-error">
            <AlertIcon />
          </span>
          <div className="min-w-0 text-sm">
            <p className="font-medium">{state.message}</p>
            {state.conflict && (
              <Link
                href={`/${lang}/shipment/${shipmentId}`}
                className="mt-1 inline-block font-medium text-foreground underline hover:no-underline"
              >
                {dict.shipment.actions.refresh}
              </Link>
            )}
          </div>
        </div>
      )}

      {options.length === 0 ? (
        <p className="text-sm text-sidebar-foreground">{t.noOptions}</p>
      ) : (
        <div>
          {/* Column titles from sm up; below that each field carries its own label. */}
          <div
            aria-hidden="true"
            className="hidden grid-cols-[minmax(0,1fr)_6rem_7rem_6rem_auto] items-center gap-3 border-b border-border pb-2 text-xs font-medium text-sidebar-foreground sm:grid"
          >
            <span>{t.table.line} · {t.table.colorSize}</span>
            <span className="text-end">{t.table.cartons}</span>
            <span className="text-end">{t.table.unitsPerCarton}</span>
            <span className="text-end">{t.table.qty}</span>
            <span />
          </div>
          {rows.map((row, i) => {
            const base = `pack-row-${i}`;
            const option = options.find((candidate) => packKey(candidate) === row.key);
            const sizeProblem = problem(i, "option");
            const cartonsProblem = problem(i, "cartons");
            const unitsProblem = problem(i, "units");
            const describedBy =
              [option ? `${base}-left` : null, sizeProblem ? `${base}-option-error` : null]
                .filter(Boolean)
                .join(" ") || undefined;
            return (
              <div key={i} className={`${ROW_GRID} border-t border-border first:border-t-0`}>
                <div>
                  <label htmlFor={rowFieldId(i, "size")} className="text-sm font-medium sm:sr-only">
                    {rowLabel(t.optionLabel, i)}
                  </label>
                  <Combobox
                    id={rowFieldId(i, "size")}
                    options={choices}
                    value={row.key}
                    onValueChange={(key) => updateRow(i, { key })}
                    placeholder={t.optionPlaceholder}
                    invalid={sizeProblem ? true : undefined}
                    describedBy={describedBy}
                    className={`mt-1.5 ${CONTROL}`}
                  />
                  {option && (
                    <p id={`${base}-left`} className="mt-1 text-xs text-sidebar-foreground">
                      {t.remaining.replace("{left}", String(option.remainingQty)).replace("{ordered}", String(option.orderedQty))}
                    </p>
                  )}
                  {sizeProblem && (
                    <p id={`${base}-option-error`} className="mt-1 text-xs text-error">
                      {sizeProblem}
                    </p>
                  )}
                </div>
                <div>
                  <label htmlFor={rowFieldId(i, "cartons")} className="text-sm font-medium sm:sr-only">
                    {rowLabel(t.cartonsLabel, i)}
                  </label>
                  <input
                    id={rowFieldId(i, "cartons")}
                    type="number"
                    min={1}
                    step={1}
                    inputMode="numeric"
                    autoComplete="off"
                    value={row.cartons}
                    onChange={(e) => updateRow(i, { cartons: e.target.value })}
                    aria-invalid={cartonsProblem ? true : undefined}
                    aria-describedby={cartonsProblem ? `${base}-cartons-error` : undefined}
                    className={`mt-1.5 ${CONTROL}`}
                  />
                  {cartonsProblem && (
                    <p id={`${base}-cartons-error`} className="mt-1 text-xs text-error">
                      {cartonsProblem}
                    </p>
                  )}
                </div>
                <div>
                  <label htmlFor={rowFieldId(i, "units")} className="text-sm font-medium sm:sr-only">
                    {rowLabel(t.unitsLabel, i)}
                  </label>
                  <input
                    id={rowFieldId(i, "units")}
                    type="number"
                    min={1}
                    step={1}
                    inputMode="numeric"
                    autoComplete="off"
                    value={row.unitsPerCarton}
                    onChange={(e) => updateRow(i, { unitsPerCarton: e.target.value })}
                    aria-invalid={unitsProblem ? true : undefined}
                    aria-describedby={unitsProblem ? `${base}-units-error` : undefined}
                    className={`mt-1.5 ${CONTROL}`}
                  />
                  {unitsProblem && (
                    <p id={`${base}-units-error`} className="mt-1 text-xs text-error">
                      {unitsProblem}
                    </p>
                  )}
                </div>
                <div>
                  <p className="text-sm font-medium sm:sr-only">{rowLabel(t.qtyLabel, i)}</p>
                  <p className="mt-1.5 text-sm leading-10 tabular-nums sm:text-end">{rowQty(row) ?? "—"}</p>
                </div>
                <button
                  type="button"
                  onClick={() => removeRow(i)}
                  aria-label={rowLabel(t.removeRowLabel, i)}
                  className="flex h-10 items-center justify-center rounded-lg border border-border px-2.5 text-xs font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                >
                  {t.removeRow}
                </button>
              </div>
            );
          })}
        </div>
      )}

      {options.length > 0 && (
        <>
          <div className="flex flex-wrap items-center justify-between gap-3">
            <button
              type="button"
              id="pack-add-row"
              onClick={addRow}
              className="inline-flex h-10 items-center gap-2 rounded-lg border border-border px-3 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
            >
              <PlusIcon />
              {t.addRow}
            </button>
            {hasRows && (
              <p className="text-sm text-sidebar-foreground">
                {t.editorTotal.replace("{cartons}", String(liveCartons)).replace("{qty}", String(liveUnits))}
              </p>
            )}
          </div>
          {hasRows && liveCartons !== cartons && (
            <div className="flex gap-3 rounded-lg bg-lightwarning p-4">
              <span aria-hidden="true" className="mt-0.5 text-warning">
                <AlertIcon />
              </span>
              <p className="min-w-0 text-sm font-medium">
                {t.mismatch.replace("{packed}", String(liveCartons)).replace("{cartons}", String(cartons))}
              </p>
            </div>
          )}
        </>
      )}

      <div className="flex items-center justify-end gap-2">
        <button type="button" onClick={onCancel} disabled={pending} className={GHOST}>
          {t.cancel}
        </button>
        <button type="submit" disabled={pending || options.length === 0} className={PRIMARY}>
          {pending ? t.saving : t.save}
        </button>
      </div>
    </form>
  );
}
