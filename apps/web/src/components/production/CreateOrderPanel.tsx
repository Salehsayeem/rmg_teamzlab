"use client";

import { useActionState, useMemo, useState } from "react";
import Link from "next/link";
import { AlertIcon } from "@/components/icons";
import { Combobox } from "@/components/Combobox";
import { createProductionOrder, updateProductionOrder, type ProductionActionState } from "@/lib/actions/production";
import type { Dict, Lang } from "@/lib/i18n/getDict";

const CONTROL =
  "h-10 w-full rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

/** One selectable reference-data option (`{style.code} · v{n}` / `{facility.code} · {name}`; raw id on degrade). */
export type Option = { id: string; label: string };

const INITIAL: ProductionActionState = { status: "idle" };

export function CreateOrderPanel({
  lang,
  dict,
  versions,
  facilities,
  action,
  initial,
  submitLabel,
  cancelHref,
}: {
  lang: Lang;
  dict: Dict;
  versions: Option[];
  facilities: Option[];
  /** Edit screens pass their bound update action; the default is the create action. */
  action?: (state: ProductionActionState, formData: FormData) => Promise<ProductionActionState>;
  /** Edit screens seed the Draft order's fields; create omits it (code stays editable). */
  initial?: {
    styleVersionId: string;
    facilityId: string;
    plannedQty: string;
    orderDate: string;
    dueDate: string;
    revision: number;
  };
  submitLabel?: string;
  cancelHref?: string;
}) {
  const t = dict.production;
  const [state, formAction, pending] = useActionState(
    (action ?? createProductionOrder.bind(null, lang)) as (
      state: ProductionActionState,
      formData: FormData,
    ) => Promise<ProductionActionState>,
    INITIAL,
  );
  const [code, setCode] = useState("");
  const [styleVersionId, setStyleVersionId] = useState(initial?.styleVersionId ?? "");
  const [facilityId, setFacilityId] = useState(initial?.facilityId ?? "");
  const [plannedQty, setPlannedQty] = useState(initial?.plannedQty ?? "");
  const [orderDate, setOrderDate] = useState(initial?.orderDate ?? "");
  const [dueDate, setDueDate] = useState(initial?.dueDate ?? "");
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

  // Serialize the controlled state into the wire shape (ProductionOrderCreateRequest):
  // optional fields go out as nulls when empty; junk qty coerces to 0 so the server's
  // "greater than zero" rule answers with a field message (the server is the validator).
  const payload = JSON.stringify({
    code: code.trim() || null,
    styleVersionId,
    facilityId: facilityId || null,
    plannedQty: Number(plannedQty) || 0,
    orderDate,
    dueDate,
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
              <Link href={cancelHref ?? `/${lang}/production`} className="mt-1 inline-block font-medium text-foreground underline hover:no-underline">
                {t.detail.back}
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
            <label htmlFor="production-code" className="text-sm font-medium">{t.form.code}</label>
            <input
              id="production-code"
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
              aria-describedby={fieldError("code") ? "production-code-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("code") && (
              <p id="production-code-error" className="mt-1 text-xs text-error">
                {fieldError("code")}
              </p>
            )}
          </div>
          )}
          <div>
            <label htmlFor="production-style-version" className="text-sm font-medium">{t.form.styleVersion}</label>
            <Combobox
              id="production-style-version"
              options={versions.map((option) => ({ id: option.id, label: option.label }))}
              value={styleVersionId}
              onValueChange={(id) => {
                setStyleVersionId(id);
                markTouched("styleVersionId");
              }}
              placeholder={t.form.styleVersionPlaceholder}
              invalid={problemFor("styleVersionId") ? true : undefined}
              describedBy={fieldError("styleVersionId") ? "production-style-version-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("styleVersionId") && (
              <p id="production-style-version-error" className="mt-1 text-xs text-error">
                {fieldError("styleVersionId")}
              </p>
            )}
          </div>
        </div>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <div>
            <label htmlFor="production-facility" className="text-sm font-medium">{t.form.facility}</label>
            <Combobox
              id="production-facility"
              options={facilities.map((option) => ({ id: option.id, label: option.label }))}
              value={facilityId}
              onValueChange={(id) => {
                setFacilityId(id);
                markTouched("facilityId");
              }}
              placeholder={t.form.facilityPlaceholder}
              invalid={problemFor("facilityId") ? true : undefined}
              describedBy={fieldError("facilityId") ? "production-facility-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("facilityId") && (
              <p id="production-facility-error" className="mt-1 text-xs text-error">
                {fieldError("facilityId")}
              </p>
            )}
          </div>
          <div>
            <label htmlFor="production-planned-qty" className="text-sm font-medium">{t.form.plannedQty}</label>
            <input
              id="production-planned-qty"
              type="number"
              required
              min={1}
              step="any"
              value={plannedQty}
              onChange={(e) => {
                setPlannedQty(e.target.value);
                markTouched("plannedQty");
              }}
              aria-invalid={problemFor("plannedQty") ? true : undefined}
              aria-describedby={fieldError("plannedQty") ? "production-planned-qty-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("plannedQty") && (
              <p id="production-planned-qty-error" className="mt-1 text-xs text-error">
                {fieldError("plannedQty")}
              </p>
            )}
          </div>
        </div>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <div>
            <label htmlFor="production-order-date" className="text-sm font-medium">{t.form.orderDate}</label>
            <input
              id="production-order-date"
              type="date"
              required
              value={orderDate}
              onChange={(e) => {
                setOrderDate(e.target.value);
                markTouched("orderDate");
              }}
              aria-invalid={problemFor("orderDate") ? true : undefined}
              aria-describedby={fieldError("orderDate") ? "production-order-date-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("orderDate") && (
              <p id="production-order-date-error" className="mt-1 text-xs text-error">
                {fieldError("orderDate")}
              </p>
            )}
          </div>
          <div>
            <label htmlFor="production-due-date" className="text-sm font-medium">{t.form.dueDate}</label>
            <input
              id="production-due-date"
              type="date"
              required
              value={dueDate}
              onChange={(e) => {
                setDueDate(e.target.value);
                markTouched("dueDate");
              }}
              aria-invalid={problemFor("dueDate") ? true : undefined}
              aria-describedby={fieldError("dueDate") ? "production-due-date-error" : undefined}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("dueDate") && (
              <p id="production-due-date-error" className="mt-1 text-xs text-error">
                {fieldError("dueDate")}
              </p>
            )}
          </div>
        </div>
        <div className="mt-2 flex items-center justify-end gap-2">
          <Link
            href={cancelHref ?? `/${lang}/production`}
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
