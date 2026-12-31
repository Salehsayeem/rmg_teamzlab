"use server";

import { redirect } from "next/navigation";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";
import type { CostSheetCreateRequest, CostSheetDto } from "@/lib/costing";

export type CostingActionState = {
  status: "idle" | "error" | "conflict";
  /** Banner-level message (network / unexpected / business-rule failures). */
  message?: string;
  /** COSTING_REVISION_CONFLICT: the banner gains a reload-to-latest affordance. */
  conflict?: boolean;
  /** Field-keyed messages (VALIDATION_FAILED / QTY_POSITIVE errors object). */
  fieldErrors?: Record<string, string[]>;
  /** COSTING_REVISION_CONFLICT: the current revision refetched after the 409. */
  currentRevision?: number;
};

/** A plausible uuid (the IdempotencyFilter keys on it; junk falls back to a fresh one). */
const UUIDISH = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const idemKey = (value: unknown) =>
  typeof value === "string" && UUIDISH.test(value) ? value : crypto.randomUUID();

/**
 * Creates a cost sheet via POST /cst/cost-sheets. cst.costing.create is
 * re-checked here so direct POSTs to the action cannot create. The
 * Idempotency-Key is generated client-side once per logical submission (the
 * form's hidden field regenerates it only when the payload changes). Success
 * navigates to the detail page: redirect() unwinds via a thrown sentinel, so it
 * sits outside the try.
 */
export async function createCosting(
  lang: Lang,
  _prevState: CostingActionState,
  formData: FormData,
): Promise<CostingActionState> {
  if (!(await can("cst.costing.create"))) {
    return { status: "error", message: getDict(lang).costing.errors.generic };
  }

  let payload: CostSheetCreateRequest;
  try {
    payload = JSON.parse(String(formData.get("payload"))) as CostSheetCreateRequest;
  } catch {
    return { status: "error", message: getDict(lang).costing.errors.network };
  }

  // Binding backstop: an empty style version fails the JSON Guid bind as a bare 400
  // (no VALIDATION_FAILED) — surface it as the per-field required error.
  if (!payload.styleVersionId) {
    return { status: "error", fieldErrors: { styleVersionId: [getDict(lang).costing.errors.required] } };
  }

  let newId: string;
  try {
    const { data } = await apiFetch<CostSheetDto>("/cst/cost-sheets", {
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
      const t = getDict(lang).costing.errors;
      if (e.code === "COSTING_CODE_TAKEN") {
        return { status: "error", fieldErrors: { code: [t.codeTaken] } };
      }
      if (e.code === "QTY_POSITIVE") {
        return { status: "error", message: t.qtyPositive, fieldErrors: e.fieldErrors };
      }
      if (e.code === "STYLE_VERSION_NOT_APPROVED") {
        return { status: "error", message: t.styleVersionNotApproved };
      }
      if (e.code === "NO_RELEASED_BOM") {
        return { status: "error", message: t.noReleasedBom };
      }
      if (e.code === "COSTING_LINE_MATERIAL_INVALID") {
        return { status: "error", message: t.materialInvalid };
      }
      if (e.code === "COSTING_LINE_INVALID_UOM") {
        return { status: "error", message: t.uomInvalid };
      }
      return {
        status: "error",
        message: e.code === "VALIDATION_FAILED" ? t.validationFailed : t.generic,
        fieldErrors: e.fieldErrors,
      };
    }
    return { status: "error", message: getDict(lang).costing.errors.network };
  }

  redirect(`/${lang}/costing/${newId}`);
}

/**
 * Submits a Draft sheet via POST /cst/cost-sheets/{id}/submit (no body).
 * cst.costing.edit is re-checked here. Success redirects back to the detail
 * page, where the status badge flips.
 */
export async function submitCosting(lang: Lang, id: string): Promise<CostingActionState> {
  if (!(await can("cst.costing.edit"))) {
    return { status: "error", message: getDict(lang).costing.errors.generic };
  }
  try {
    await apiFetch(`/cst/cost-sheets/${id}/submit`, {
      method: "POST",
      headers: { "Idempotency-Key": crypto.randomUUID() },
    });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).costing.errors;
      if (e.code === "INVALID_STATE") return { status: "error", message: t.invalidState };
      if (e.code === "MAKER_CHECKER_VIOLATION") return { status: "error", message: t.makerChecker };
      if (e.code === "NO_LINES") return { status: "error", message: t.noLines };
      if (e.code === "COSTING_REVISION_CONFLICT") return { status: "conflict" };
      return { status: "error", message: t.generic };
    }
    return { status: "error", message: getDict(lang).costing.errors.network };
  }
  redirect(`/${lang}/costing/${id}`);
}

/**
 * Approves a Submitted sheet via POST /cst/cost-sheets/{id}/approve with the
 * loaded detail's revision as expectedRevision. The endpoint is [Idempotent]
 * and the client keeps one Idempotency-Key per (sheet, revision) — stable
 * across retries of the same logical attempt, so a retry after a lost response
 * replays the first result instead of double-writing; a revision change
 * regenerates it. A 409 COSTING_REVISION_CONFLICT refetches the sheet so the
 * banner can offer a refresh to the current revision. Success redirects back to
 * the detail page.
 */
export async function approveCosting(
  lang: Lang,
  id: string,
  expectedRevision: number,
  idempotencyKey: string,
): Promise<CostingActionState> {
  if (!(await can("cst.costing.approve"))) {
    return { status: "error", message: getDict(lang).costing.errors.generic };
  }
  try {
    await apiFetch<CostSheetDto>(`/cst/cost-sheets/${id}/approve`, {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "Idempotency-Key": idemKey(idempotencyKey),
      },
      body: JSON.stringify({ expectedRevision }),
    });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).costing.errors;
      if (e.code === "COSTING_REVISION_CONFLICT") {
        // The stale tab cannot know the current revision — refetch it for the banner.
        let currentRevision: number | undefined;
        try {
          currentRevision = (await apiFetch<CostSheetDto>(`/cst/cost-sheets/${id}`)).data.revision;
        } catch {
          // banner still renders; the refresh link reloads the page anyway
        }
        return { status: "conflict", currentRevision };
      }
      if (e.code === "QUOTE_BELOW_FLOOR") return { status: "error", message: t.quoteBelowFloor };
      if (e.code === "MAKER_CHECKER_VIOLATION") return { status: "error", message: t.makerChecker };
      if (e.code === "INVALID_STATE") return { status: "error", message: t.invalidState };
      return { status: "error", message: t.generic };
    }
    return { status: "error", message: getDict(lang).costing.errors.network };
  }
  redirect(`/${lang}/costing/${id}`);
}
