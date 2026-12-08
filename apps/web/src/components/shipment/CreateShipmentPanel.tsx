"use client";

import { useActionState, useMemo, useState } from "react";
import Link from "next/link";
import { AlertIcon } from "@/components/icons";
import { Combobox } from "@/components/Combobox";
import { createShipment, updateShipment, type ShipmentActionState } from "@/lib/actions/shipment";
import type { Dict, Lang } from "@/lib/i18n/getDict";

const CONTROL =
  "h-10 w-full rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

/** One selectable reference row (order / facility; raw id on reference degrade). */
export type RefOption = { id: string; label: string };

const INITIAL: ShipmentActionState = { status: "idle" };

export function CreateShipmentPanel({
  lang,
  dict,
  orders,
  facilities,
  action,
  initial,
  submitLabel,
  cancelHref,
}: {
  lang: Lang;
  dict: Dict;
  orders: RefOption[];
  facilities: RefOption[];
  /** Edit screens pass their bound update action; the default is the create action. */
  action?: (state: ShipmentActionState, formData: FormData) => Promise<ShipmentActionState>;
  /** Edit screens seed the Draft shipment's fields; create omits it (code stays editable). */
  initial?: {
    customerOrderId: string;
    facilityId: string;
    cartons: string;
    shipmentDate: string;
    carrier: string;
    consignmentNo: string;
    revision: number;
  };
  submitLabel?: string;
  cancelHref?: string;
}) {
  const t = dict.shipment;
  const [state, formAction, pending] = useActionState(
    (action ?? createShipment.bind(null, lang)) as (
      state: ShipmentActionState,
      formData: FormData,
    ) => Promise<ShipmentActionState>,
    INITIAL,
  );
  const [code, setCode] = useState("");
  const [customerOrderId, setCustomerOrderId] = useState(initial?.customerOrderId ?? "");
  const [facilityId, setFacilityId] = useState(initial?.facilityId ?? "");
  const [cartons, setCartons] = useState(initial?.cartons ?? "");
  const [shipmentDate, setShipmentDate] = useState(initial?.shipmentDate ?? "");
  const [carrier, setCarrier] = useState(initial?.carrier ?? "");
  const [consignmentNo, setConsignmentNo] = useState(initial?.consignmentNo ?? "");
  // Problem messages stay hidden on a pristine form; the first submit attempt
  // (or a touch of the offending field) reveals them.
  const [attempted, setAttempted] = useState(false);
  const [touched, setTouched] = useState<Set<string>>(new Set());
  const markTouched = (scope: string) =>
    setTouched((prev) => {
      if (prev.has(scope)) return prev;
      const next = new Set(prev);
      next.add(scope);
      return next;
    });

  // Serialize the controlled state into the wire shape (ShipmentCreateRequest):
  // optional text fields go out as nulls when empty; the server is the validator.
  const payload = JSON.stringify({
    code: code.trim() || null,
    customerOrderId,
    facilityId: facilityId || null,
    cartons: cartons === "" ? 0 : Number(cartons),
    shipmentDate: shipmentDate || null,
    carrier: carrier.trim() || null,
    consignmentNo: consignmentNo.trim() || null,
  });

  // One Idempotency-Key per logical submission: stable while the payload is
  // unchanged (a retry after a lost response replays), regenerated whenever any
  // field edit changes the payload (that is a new logical attempt).
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const idempotencyKey = useMemo(() => crypto.randomUUID(), [payload]);

  const fieldError = (field: string) => state.fieldErrors?.[field]?.[0];
  const revealed = (scope: string) => attempted || touched.has(scope);
  const problemFor = (scope: string) => (revealed(scope) ? fieldError(scope) : undefined);

  return (
    <section className="rounded-lg border border-border bg-card p-6">
      {state.status !== "idle" && state.message && (
        <div role="alert" className="mb-4 flex gap-3 rounded-lg bg-lighterror p-4">
          <span aria-hidden="true" className="mt-0.5 text-error">
            <AlertIcon />
          </span>
          <div className="min-w-0 text-sm">
            <p className="font-medium">{state.message}</p>
            {state.conflict && (
              <Link href={cancelHref ?? `/${lang}/shipment`} className="mt-1 inline-block font-medium text-foreground underline hover:no-underline">
                {t.actions.refresh}
              </Link>
            )}
          </div>
        </div>
      )}
      <form
        action={formAction}
        onSubmit={() => {
          // The first submit attempt reveals touched-gated markers and server
          // field errors (the form is noValidate; the server is the validator).
          setAttempted(true);
        }}
        className="flex flex-col gap-4"
        noValidate
      >
        <input type="hidden" name="payload" value={payload} />
        <input type="hidden" name="idempotencyKey" value={idempotencyKey} />
        {initial && <input type="hidden" name="expectedRevision" value={initial.revision} />}
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          {!initial && (
          <div>
            <label htmlFor="shipment-code" className="text-sm font-medium">{t.form.code}</label>
            <input
              id="shipment-code"
              type="text"
              required
              autoComplete="off"
              placeholder={t.form.codePlaceholder}
              value={code}
              onChange={(e) => {
                setCode(e.target.value);
                markTouched("code");
              }}
              aria-invalid={problemFor("code") ? true : undefined}
              aria-describedby={fieldError("code") ? "shipment-code-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("code") && (
              <p id="shipment-code-error" className="mt-1 text-xs text-error">
                {fieldError("code")}
              </p>
            )}
          </div>
          )}
          <div>
            <label htmlFor="shipment-customer-order" className="text-sm font-medium">{t.form.customerOrder}</label>
            <Combobox
              id="shipment-customer-order"
              options={orders.map((option) => ({ id: option.id, label: option.label }))}
              value={customerOrderId}
              onValueChange={(id) => {
                setCustomerOrderId(id);
                markTouched("customerOrderId");
              }}
              placeholder={t.form.customerOrderPlaceholder}
              invalid={problemFor("customerOrderId") ? true : undefined}
              describedBy={fieldError("customerOrderId") ? "shipment-customer-order-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("customerOrderId") && (
              <p id="shipment-customer-order-error" className="mt-1 text-xs text-error">
                {fieldError("customerOrderId")}
              </p>
            )}
          </div>
        </div>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <div>
            <label htmlFor="shipment-facility" className="text-sm font-medium">{t.form.facility}</label>
            <Combobox
              id="shipment-facility"
              options={facilities.map((option) => ({ id: option.id, label: option.label }))}
              value={facilityId}
              onValueChange={(id) => {
                setFacilityId(id);
                markTouched("facilityId");
              }}
              placeholder={t.form.facilityPlaceholder}
              invalid={problemFor("facilityId") ? true : undefined}
              describedBy={fieldError("facilityId") ? "shipment-facility-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("facilityId") && (
              <p id="shipment-facility-error" className="mt-1 text-xs text-error">
                {fieldError("facilityId")}
              </p>
            )}
          </div>
          <div>
            <label htmlFor="shipment-cartons" className="text-sm font-medium">{t.form.cartons}</label>
            <input
              id="shipment-cartons"
              type="number"
              required
              min={1}
              step={1}
              value={cartons}
              onChange={(e) => {
                setCartons(e.target.value);
                markTouched("cartons");
              }}
              aria-invalid={problemFor("cartons") ? true : undefined}
              aria-describedby={fieldError("cartons") ? "shipment-cartons-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("cartons") && (
              <p id="shipment-cartons-error" className="mt-1 text-xs text-error">
                {fieldError("cartons")}
              </p>
            )}
          </div>
        </div>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <div>
            <label htmlFor="shipment-date" className="text-sm font-medium">{t.form.shipmentDate}</label>
            <input
              id="shipment-date"
              type="date"
              required
              value={shipmentDate}
              onChange={(e) => {
                setShipmentDate(e.target.value);
                markTouched("shipmentDate");
              }}
              aria-invalid={problemFor("shipmentDate") ? true : undefined}
              aria-describedby={fieldError("shipmentDate") ? "shipment-date-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("shipmentDate") && (
              <p id="shipment-date-error" className="mt-1 text-xs text-error">
                {fieldError("shipmentDate")}
              </p>
            )}
          </div>
          <div>
            <label htmlFor="shipment-carrier" className="text-sm font-medium">{t.form.carrier}</label>
            <input
              id="shipment-carrier"
              type="text"
              autoComplete="off"
              placeholder={t.form.carrierPlaceholder}
              value={carrier}
              onChange={(e) => {
                setCarrier(e.target.value);
                markTouched("carrier");
              }}
              aria-invalid={problemFor("carrier") ? true : undefined}
              aria-describedby={fieldError("carrier") ? "shipment-carrier-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("carrier") && (
              <p id="shipment-carrier-error" className="mt-1 text-xs text-error">
                {fieldError("carrier")}
              </p>
            )}
          </div>
        </div>
        <div>
          <label htmlFor="shipment-consignment-no" className="text-sm font-medium">{t.form.consignmentNo}</label>
          <input
            id="shipment-consignment-no"
            type="text"
            autoComplete="off"
            placeholder={t.form.consignmentNoPlaceholder}
            value={consignmentNo}
            onChange={(e) => {
              setConsignmentNo(e.target.value);
              markTouched("consignmentNo");
            }}
            aria-invalid={problemFor("consignmentNo") ? true : undefined}
            aria-describedby={fieldError("consignmentNo") ? "shipment-consignment-no-error" : undefined}
            className={`mt-1.5 ${CONTROL}`}
          />
          {fieldError("consignmentNo") && (
            <p id="shipment-consignment-no-error" className="mt-1 text-xs text-error">
              {fieldError("consignmentNo")}
            </p>
          )}
        </div>
        <div className="mt-2 flex items-center justify-end gap-2">
          <Link
            href={cancelHref ?? `/${lang}/shipment`}
            className="flex h-10 items-center rounded-lg border border-border px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {t.form.cancel}
          </Link>
          <button
            type="submit"
            disabled={pending}
            className="flex h-10 items-center justify-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {submitLabel
              ? (pending ? t.form.saving : submitLabel)
              : (pending ? t.form.submitting : t.form.submit)}
          </button>
        </div>
      </form>
    </section>
  );
}
