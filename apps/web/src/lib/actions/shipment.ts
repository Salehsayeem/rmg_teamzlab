"use server";

import { redirect } from "next/navigation";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";
import type { ShipmentCreateRequest, ShipmentDto } from "@/lib/shipment";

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
 * is generated client-side once per logical submission; creates carry no
 * revision guard (R-FE-6). Success navigates to the detail page: redirect()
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
