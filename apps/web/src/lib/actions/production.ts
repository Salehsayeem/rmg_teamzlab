"use server";

import { redirect } from "next/navigation";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";
import type { ProductionOrderCreateRequest, ProductionOrderDto } from "@/lib/production";

export type ProductionActionState = {
  status: "idle" | "error" | "conflict";
  /** Banner-level message (network / unexpected / business-rule failures). */
  message?: string;
  /** Field-keyed messages (VALIDATION_FAILED / ENG_ORDER_CODE_TAKEN). */
  fieldErrors?: Record<string, string[]>;
  /** ENG_ORDER_REVISION_CONFLICT: the banner gains a refresh-to-latest affordance (no revision refetch — R-FE-6). */
  conflict?: boolean;
};

/** A plausible uuid (the IdempotencyFilter keys on it; junk falls back to a fresh one). */
const UUIDISH = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const idemKey = (value: unknown) =>
  typeof value === "string" && UUIDISH.test(value) ? value : crypto.randomUUID();

/**
 * Creates a production order via POST /eng/production-orders. eng.order.create is
 * re-checked here so direct POSTs to the action cannot create (R-FE-3). The
 * Idempotency-Key is generated client-side once per logical submission (the
 * form's hidden field regenerates it only when the payload changes); creates
 * carry no revision guard (R-FE-6). Success navigates to the detail page:
 * redirect() unwinds via a thrown sentinel, so it sits outside the try.
 */
export async function createProductionOrder(
  lang: Lang,
  _prevState: ProductionActionState,
  formData: FormData,
): Promise<ProductionActionState> {
  if (!(await can("eng.order.create"))) {
    return { status: "error", message: getDict(lang).production.errors.generic };
  }

  let payload: ProductionOrderCreateRequest;
  try {
    payload = JSON.parse(String(formData.get("payload"))) as ProductionOrderCreateRequest;
  } catch {
    return { status: "error", message: getDict(lang).production.errors.network };
  }

  let newId: string;
  try {
    const { data } = await apiFetch<ProductionOrderDto>("/eng/production-orders", {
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
      const t = getDict(lang).production.errors;
      if (e.code === "ENG_ORDER_CODE_TAKEN") {
        return { status: "error", fieldErrors: { code: [t.codeTaken] } };
      }
      if (e.code === "STYLE_VERSION_NOT_APPROVED") {
        return { status: "error", message: t.styleVersionNotApproved };
      }
      // Unknown (or other-tenant) style version — the only 404 the create endpoint emits.
      if (e.code === "NOT_FOUND") {
        return { status: "error", message: t.styleVersionNotFound };
      }
      // plannedQty <= 0 / dueDate < orderDate / missing fields land here as per-field messages.
      if (e.code === "VALIDATION_FAILED") {
        return { status: "error", message: t.validationFailed, fieldErrors: e.fieldErrors };
      }
      return { status: "error", message: t.generic };
    }
    return { status: "error", message: getDict(lang).production.errors.network };
  }

  redirect(`/${lang}/production/${newId}`);
}
