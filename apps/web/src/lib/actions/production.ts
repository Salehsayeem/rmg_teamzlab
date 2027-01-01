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
 * Idempotency-Key is generated client-side once per logical submission; the
 * create endpoint is NOT [Idempotent] (only costing is), so a lost-response
 * retry re-executes the POST — bounded by the unique-code 422, not a replay
 * contract. Creates carry no revision guard (R-FE-6). Success navigates to
 * the detail page:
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

  // Binding backstop: unselected version / empty dates fail the JSON bind as a
  // bare 400 (no VALIDATION_FAILED) — surface them as per-field requireds.
  const missing: Record<string, string[]> = {};
  const errs = getDict(lang).production.errors;
  if (!payload.styleVersionId) missing.styleVersionId = [errs.required];
  if (!payload.orderDate) missing.orderDate = [errs.required];
  if (!payload.dueDate) missing.dueDate = [errs.required];
  if (Object.keys(missing).length > 0) return { status: "error", fieldErrors: missing };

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

/**
 * Updates a Draft order via PUT /eng/production-orders/{id} (edit screen). The
 * code is immutable post-create (ruled), so the wire body omits it; the same
 * ProductionOrderCreateRequest hidden payload carries the editable fields.
 * eng.order.edit is re-checked here so direct POSTs to the action cannot write.
 * Same binding backstops as create; a 409 conflict keeps the values and the
 * banner gains the refresh affordance. Updates are not idempotent — no
 * Idempotency-Key. Success navigates to the detail:
 * redirect() unwinds via a thrown sentinel, so it sits outside the try.
 */
export async function updateProductionOrder(
  lang: Lang,
  id: string,
  _prevState: ProductionActionState,
  formData: FormData,
): Promise<ProductionActionState> {
  if (!(await can("eng.order.edit"))) {
    return { status: "error", message: getDict(lang).production.errors.generic };
  }

  let payload: ProductionOrderCreateRequest;
  try {
    payload = JSON.parse(String(formData.get("payload"))) as ProductionOrderCreateRequest;
  } catch {
    return { status: "error", message: getDict(lang).production.errors.network };
  }

  // Binding backstop: unselected version / empty dates fail the JSON bind as a
  // bare 400 (no VALIDATION_FAILED) — surface them as per-field requireds.
  const missing: Record<string, string[]> = {};
  const errs = getDict(lang).production.errors;
  if (!payload.styleVersionId) missing.styleVersionId = [errs.required];
  if (!payload.orderDate) missing.orderDate = [errs.required];
  if (!payload.dueDate) missing.dueDate = [errs.required];
  if (Object.keys(missing).length > 0) return { status: "error", fieldErrors: missing };

  try {
    await apiFetch<ProductionOrderDto>(`/eng/production-orders/${id}`, {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        styleVersionId: payload.styleVersionId,
        facilityId: payload.facilityId,
        plannedQty: payload.plannedQty,
        orderDate: payload.orderDate,
        dueDate: payload.dueDate,
        expectedRevision: Number(formData.get("expectedRevision")),
      }),
    });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).production.errors;
      if (e.status === 409) {
        return { status: "conflict", message: t.conflict, conflict: true };
      }
      if (e.code === "STYLE_VERSION_NOT_APPROVED") {
        return { status: "error", message: t.styleVersionNotApproved };
      }
      // plannedQty <= 0 / dueDate < orderDate / missing fields land here as per-field messages.
      if (e.code === "VALIDATION_FAILED") {
        return { status: "error", message: t.validationFailed, fieldErrors: e.fieldErrors };
      }
      return { status: "error", message: t.generic };
    }
    return { status: "error", message: getDict(lang).production.errors.network };
  }

  redirect(`/${lang}/production/${id}`);
}

/**
 * Releases a Draft order via POST /eng/production-orders/{id}/release (no body).
 * eng.order.release is re-checked here so a direct POST to the action cannot
 * release (R-FE-3). No expectedRevision anywhere (R-FE-6): a concurrent update
 * lands as the 409 ENG_ORDER_REVISION_CONFLICT refresh banner instead. The
 * endpoint is not [Idempotent] (the release decision is xmin-guarded only,
 * R-ENG-3), so no Idempotency-Key is sent. Success redirects back to the detail
 * page, where the status badge flips.
 */
export async function releaseProductionOrder(lang: Lang, id: string): Promise<ProductionActionState> {
  if (!(await can("eng.order.release"))) {
    return { status: "error", message: getDict(lang).production.errors.generic };
  }
  try {
    await apiFetch(`/eng/production-orders/${id}/release`, { method: "POST" });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).production.errors;
      if (e.code === "INVALID_STATE") return { status: "error", message: t.invalidState };
      if (e.code === "MAKER_CHECKER_VIOLATION") return { status: "error", message: t.makerChecker };
      // The version has no released BOM to capture — a rule, not a hiccup: say so by name.
      if (e.code === "NO_RELEASED_BOM") return { status: "error", message: t.noReleasedBom };
      if (e.code === "ENG_ORDER_REVISION_CONFLICT") return { status: "conflict", conflict: true };
      return { status: "error", message: t.generic };
    }
    return { status: "error", message: getDict(lang).production.errors.network };
  }
  redirect(`/${lang}/production/${id}`);
}
