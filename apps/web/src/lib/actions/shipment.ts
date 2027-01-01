"use server";

import { redirect } from "next/navigation";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Dict, type Lang } from "@/lib/i18n/getDict";
import type { ShipmentCreateRequest, ShipmentDto, ShipmentPackLineInput, ShipmentPackListDto } from "@/lib/shipment";

export type ShipmentActionState = {
  status: "idle" | "error" | "conflict";
  /** Banner-level message (network / unexpected / business-rule failures). */
  message?: string;
  /** Field-keyed messages (VALIDATION_FAILED / SHP_SHIPMENT_CODE_TAKEN). */
  fieldErrors?: Record<string, string[]>;
  /** SHP_SHIPMENT_REVISION_CONFLICT: the banner gains a refresh-to-latest affordance (no revision refetch — R-FE-6). */
  conflict?: boolean;
};

/** A plausible uuid (the IdempotencyFilter keys on it; junk falls back to a fresh one). */
const UUIDISH = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const idemKey = (value: unknown) =>
  typeof value === "string" && UUIDISH.test(value) ? value : crypto.randomUUID();

/**
 * Creates a shipment via POST /shp/shipments. shp.shipment.create is re-checked
 * here so direct POSTs to the action cannot create (R-FE-3). The Idempotency-Key
 * is generated client-side once per logical submission; the create endpoint is
 * NOT [Idempotent] (only costing is), so a lost-response retry re-executes the
 * POST — bounded by the unique-code 422, not a replay contract. Creates carry
 * no revision guard (R-FE-6). Success navigates to the detail page: redirect()
 * unwinds via a thrown sentinel, so it sits outside the try.
 */
export async function createShipment(
  lang: Lang,
  _prevState: ShipmentActionState,
  formData: FormData,
): Promise<ShipmentActionState> {
  if (!(await can("shp.shipment.create"))) {
    return { status: "error", message: getDict(lang).shipment.errors.generic };
  }

  let payload: ShipmentCreateRequest;
  try {
    payload = JSON.parse(String(formData.get("payload"))) as ShipmentCreateRequest;
  } catch {
    return { status: "error", message: getDict(lang).shipment.errors.network };
  }

  // Binding backstop: unselected order / empty date / fractional cartons fail
  // the JSON bind as a bare 400 (no VALIDATION_FAILED) — surface them as
  // per-field requireds. Zero cartons binds fine and stays with the service copy.
  const missing: Record<string, string[]> = {};
  const errs = getDict(lang).shipment.errors;
  if (!payload.customerOrderId) missing.customerOrderId = [errs.required];
  if (!payload.shipmentDate) missing.shipmentDate = [errs.required];
  if (!Number.isInteger(payload.cartons)) missing.cartons = [errs.required];
  if (Object.keys(missing).length > 0) return { status: "error", fieldErrors: missing };

  let newId: string;
  try {
    const { data } = await apiFetch<ShipmentDto>("/shp/shipments", {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "Idempotency-Key": idemKey(formData.get("idempotencyKey")),
      },
      body: JSON.stringify(payload),
    });
    newId = data.id;
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).shipment.errors;
      if (e.code === "SHP_SHIPMENT_CODE_TAKEN") {
        return { status: "error", fieldErrors: { code: [t.codeTaken] } };
      }
      if (e.code === "ORDER_NOT_CONFIRMED") {
        return { status: "error", message: t.orderNotConfirmed };
      }
      // Unknown (or other tenant's) customer order: indistinguishable 404.
      if (e.status === 404) {
        return { status: "error", message: t.orderNotFound };
      }
      // Junk cartons/dates/empty text fields land here as per-field messages.
      if (e.code === "VALIDATION_FAILED") {
        return { status: "error", message: t.validationFailed, fieldErrors: e.fieldErrors };
      }
      return { status: "error", message: t.generic };
    }
    return { status: "error", message: getDict(lang).shipment.errors.network };
  }

  redirect(`/${lang}/shipment/${newId}`);
}

/**
 * Updates a Draft shipment via PUT /shp/shipments/{id} (edit screen). The code
 * is immutable post-create (ruled), so the wire body omits it; the same
 * ShipmentCreateRequest hidden payload carries the editable fields.
 * shp.shipment.edit is re-checked here so direct POSTs to the action cannot
 * write (R-FE-3). Same binding backstops as createShipment; the customer order
 * must still be Confirmed (ORDER_NOT_CONFIRMED), and a 409 conflict keeps the
 * values and the banner gains the refresh affordance (EXISTING errors.conflict
 * key). Updates are NOT [Idempotent] — no Idempotency-Key. A 404 (the order or
 * shipment bumped away) degrades to the generic banner. Success navigates to
 * the detail page: redirect() unwinds via a thrown sentinel, so it sits
 * outside the try.
 */
export async function updateShipment(
  lang: Lang,
  id: string,
  _prevState: ShipmentActionState,
  formData: FormData,
): Promise<ShipmentActionState> {
  if (!(await can("shp.shipment.edit"))) {
    return { status: "error", message: getDict(lang).shipment.errors.generic };
  }

  let payload: ShipmentCreateRequest;
  try {
    payload = JSON.parse(String(formData.get("payload"))) as ShipmentCreateRequest;
  } catch {
    return { status: "error", message: getDict(lang).shipment.errors.network };
  }

  // Binding backstop: unselected order / empty date / fractional cartons fail
  // the JSON bind as a bare 400 (no VALIDATION_FAILED) — surface them as
  // per-field requireds. Zero cartons binds fine and stays with the service copy.
  const missing: Record<string, string[]> = {};
  const errs = getDict(lang).shipment.errors;
  if (!payload.customerOrderId) missing.customerOrderId = [errs.required];
  if (!payload.shipmentDate) missing.shipmentDate = [errs.required];
  if (!Number.isInteger(payload.cartons)) missing.cartons = [errs.required];
  if (Object.keys(missing).length > 0) return { status: "error", fieldErrors: missing };

  try {
    await apiFetch<ShipmentDto>(`/shp/shipments/${id}`, {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        customerOrderId: payload.customerOrderId,
        facilityId: payload.facilityId,
        cartons: payload.cartons,
        shipmentDate: payload.shipmentDate,
        carrier: payload.carrier,
        consignmentNo: payload.consignmentNo,
        expectedRevision: Number(formData.get("expectedRevision")),
      }),
    });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).shipment.errors;
      if (e.status === 409) {
        return { status: "conflict", message: t.conflict, conflict: true };
      }
      if (e.code === "ORDER_NOT_CONFIRMED") {
        return { status: "error", message: t.orderNotConfirmed };
      }
      // Unknown (or other tenant's) shipment/order: indistinguishable 404.
      if (e.status === 404) {
        return { status: "error", message: t.generic };
      }
      // Junk cartons/dates/empty text fields land here as per-field messages.
      if (e.code === "VALIDATION_FAILED") {
        return { status: "error", message: t.validationFailed, fieldErrors: e.fieldErrors };
      }
      return { status: "error", message: t.generic };
    }
    return { status: "error", message: getDict(lang).shipment.errors.network };
  }

  redirect(`/${lang}/shipment/${id}`);
}

/** Serialized pack-list payload the editor builds (matches the API's ShipmentPackLineInput rows). */
export type ShipmentPackListPayload = { lines: ShipmentPackLineInput[] };

/**
 * The API keys a row's problem by its position in the payload (`lines[j].cartons`). The
 * message is re-worded here in the page's language (Bangla is a first-class locale) and
 * stays on the field the API named, so the editor marks only what failed. Every field
 * of a pack line is either its cartons, its units per carton or part of which size it
 * names (order line, color, size — or the whole row), so nothing falls through in English.
 */
function packFieldErrors(error: ApiError, t: Dict["shipment"]): Record<string, string[]> | null {
  const fieldErrors: Record<string, string[]> = {};
  for (const field of Object.keys(error.fieldErrors)) {
    const name = field.split(".").pop() ?? field;
    const message =
      error.code === "PACK_LINE_DUPLICATE"
        ? t.errors.packDuplicate
        : error.code === "PACK_LINE_INVALID"
          ? t.errors.packInvalid
          : error.code === "SHIPMENT_OVER_ALLOCATION"
            ? t.errors.overAllocation
            : name === "cartons"
              ? t.pack.client.cartons
              : name === "unitsPerCarton"
                ? t.pack.client.units
                : t.pack.client.option;
    fieldErrors[field] = [message];
  }
  return Object.keys(fieldErrors).length > 0 ? fieldErrors : null;
}

/**
 * Replaces a Draft shipment's pack list via PUT /shp/shipments/{id}/pack-list: the
 * whole list in row order, an empty list being a clear. shp.shipment.edit is
 * re-checked here so direct POSTs to the action cannot write (R-FE-3). The
 * expectedRevision is the revision the detail page was rendered at. A failed save
 * keeps the editor mounted with every row and value in place (the house
 * form-preservation rule): a 409 SHP_SHIPMENT_REVISION_CONFLICT returns the
 * conflict banner with the refresh affordance, 422 rules return field errors on
 * the rows that broke them. Updates are NOT [Idempotent] — no Idempotency-Key.
 * Success navigates back to the detail page: redirect() unwinds via a thrown
 * sentinel, so it sits outside the try.
 */
export async function updateShipmentPackList(
  lang: Lang,
  id: string,
  _prevState: ShipmentActionState,
  formData: FormData,
): Promise<ShipmentActionState> {
  if (!(await can("shp.shipment.edit"))) {
    return { status: "error", message: getDict(lang).shipment.errors.generic };
  }

  let lines: ShipmentPackLineInput[];
  try {
    ({ lines } = JSON.parse(String(formData.get("payload"))) as ShipmentPackListPayload);
  } catch {
    return { status: "error", message: getDict(lang).shipment.errors.network };
  }

  try {
    await apiFetch<ShipmentPackListDto>(`/shp/shipments/${id}/pack-list`, {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ expectedRevision: Number(formData.get("expectedRevision")), lines }),
    });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).shipment;
      if (e.status === 409) {
        return { status: "conflict", message: t.errors.conflict, conflict: true };
      }
      // Dispatched or delivered since this page loaded: the rows stay, the banner offers the refresh.
      if (e.code === "INVALID_STATE") {
        return { status: "error", message: t.errors.invalidState, conflict: true };
      }
      // Unknown (or other tenant's) shipment: indistinguishable 404.
      if (e.status === 404) {
        return { status: "error", message: t.errors.generic };
      }
      const fieldErrors = packFieldErrors(e, t);
      if (fieldErrors) {
        return { status: "error", message: t.errors.validationFailed, fieldErrors };
      }
      return { status: "error", message: t.errors.generic };
    }
    return { status: "error", message: getDict(lang).shipment.errors.network };
  }

  redirect(`/${lang}/shipment/${id}`);
}

/**
 * Dispatches a Draft shipment via POST /shp/shipments/{id}/dispatch (no body).
 * shp.shipment.dispatch — the DECISION command — is re-checked here so a direct
 * POST to the action cannot dispatch (R-FE-3). Maker-checker-guarded upstream:
 * the creator cannot dispatch their own shipment when the tenant flag is on,
 * surfacing as the MAKER_CHECKER_VIOLATION banner branch. No expectedRevision
 * anywhere (R-FE-6): a concurrent update lands as the 409
 * SHP_SHIPMENT_REVISION_CONFLICT refresh banner instead, and the endpoint is
 * not [Idempotent] (xmin-guarded only), so no Idempotency-Key is sent. Success
 * redirects back to the detail page, where the status badge flips.
 */
export async function dispatchShipment(lang: Lang, id: string): Promise<ShipmentActionState> {
  if (!(await can("shp.shipment.dispatch"))) {
    return { status: "error", message: getDict(lang).shipment.errors.generic };
  }
  try {
    await apiFetch(`/shp/shipments/${id}/dispatch`, { method: "POST" });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).shipment.errors;
      if (e.code === "INVALID_STATE") return { status: "error", message: t.invalidState };
      if (e.code === "MAKER_CHECKER_VIOLATION") return { status: "error", message: t.makerChecker };
      // Pack-list reconciliation (R-SHP-1): both refusals are this panel's own banner.
      if (e.code === "PACK_LIST_CARTON_MISMATCH") return { status: "error", message: t.packCartonMismatch };
      if (e.code === "SHIPMENT_OVER_ALLOCATION") return { status: "error", message: t.packOverAllocation };
      if (e.code === "SHP_SHIPMENT_REVISION_CONFLICT") return { status: "conflict", conflict: true };
      return { status: "error", message: t.generic };
    }
    return { status: "error", message: getDict(lang).shipment.errors.network };
  }
  redirect(`/${lang}/shipment/${id}`);
}

/**
 * Delivers a Dispatched shipment via POST /shp/shipments/{id}/deliver (no body).
 * The OPERATIONAL command — the warehouse confirms receipt — gated by
 * shp.shipment.edit (sampling's send-by-edit rule) and re-checked here
 * (R-FE-3). Deliberately NO maker-checker branch: delivery is not a decision
 * (R-SHP-3). Same no-revision-guard ruling as dispatch (R-FE-6). Success
 * redirects back to the detail page, where Delivered is final.
 */
export async function deliverShipment(lang: Lang, id: string): Promise<ShipmentActionState> {
  if (!(await can("shp.shipment.edit"))) {
    return { status: "error", message: getDict(lang).shipment.errors.generic };
  }
  try {
    await apiFetch(`/shp/shipments/${id}/deliver`, { method: "POST" });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).shipment.errors;
      if (e.code === "INVALID_STATE") return { status: "error", message: t.invalidState };
      if (e.code === "SHP_SHIPMENT_REVISION_CONFLICT") return { status: "conflict", conflict: true };
      return { status: "error", message: t.generic };
    }
    return { status: "error", message: getDict(lang).shipment.errors.network };
  }
  redirect(`/${lang}/shipment/${id}`);
}
