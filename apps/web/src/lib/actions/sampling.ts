"use server";

import { redirect } from "next/navigation";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";
import type { SamplingRoundCreateRequest, SamplingRoundDto, SamplingRoundRejectRequest } from "@/lib/sampling";

/**
 * Updates a Draft round via PUT /smp/sampling-rounds/{id} (edit screen).
 * smp.round.edit is re-checked here so direct POSTs to the action cannot write.
 * Same hidden-payload pattern as capture; a 409 conflict keeps the values and
 * the banner gains the refresh affordance. Success navigates to the detail.
 */
export async function updateSamplingRound(
  lang: Lang,
  id: string,
  _prevState: SamplingActionState,
  formData: FormData,
): Promise<SamplingActionState> {
  if (!(await can("smp.round.edit"))) {
    return { status: "error", message: getDict(lang).sampling.errors.generic };
  }

  let payload: SamplingRoundCreateRequest;
  try {
    payload = JSON.parse(String(formData.get("payload"))) as SamplingRoundCreateRequest;
  } catch {
    return { status: "error", message: getDict(lang).sampling.errors.network };
  }

  // Binding backstop: an empty style version fails the JSON Guid bind as a bare
  // 400 (no VALIDATION_FAILED) — surface it as the per-field required error.
  if (!payload.styleVersionId) {
    return { status: "error", fieldErrors: { styleVersionId: [getDict(lang).sampling.errors.required] } };
  }

  try {
    await apiFetch<SamplingRoundDto>(`/smp/sampling-rounds/${id}`, {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        styleVersionId: payload.styleVersionId,
        roundType: payload.roundType,
        notes: payload.notes,
        expectedRevision: Number(formData.get("expectedRevision")),
      }),
    });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).sampling.errors;
      if (e.status === 409) {
        return { status: "conflict", message: t.conflict, conflict: true };
      }
      if (e.code === "STYLE_VERSION_NOT_APPROVED") {
        return { status: "error", message: t.styleVersionNotApproved };
      }
      return {
        status: "error",
        message: e.code === "VALIDATION_FAILED" ? t.validationFailed : t.generic,
        fieldErrors: e.fieldErrors,
      };
    }
    return { status: "error", message: getDict(lang).sampling.errors.network };
  }

  redirect(`/${lang}/sampling/${id}`);
}

export type SamplingActionState = {
  status: "idle" | "error" | "conflict";
  /** Banner-level message (network / unexpected / business-rule failures). */
  message?: string;
  /** Field-keyed messages (VALIDATION_FAILED / SMP_ROUND_CODE_TAKEN). */
  fieldErrors?: Record<string, string[]>;
  /** SMP_ROUND_REVISION_CONFLICT: the banner gains a refresh-to-latest affordance (no revision refetch — R-FE-6). */
  conflict?: boolean;
};

/** A plausible uuid (the IdempotencyFilter keys on it; junk falls back to a fresh one). */
const UUIDISH = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const idemKey = (value: unknown) =>
  typeof value === "string" && UUIDISH.test(value) ? value : crypto.randomUUID();

/**
 * Creates a sampling round via POST /smp/sampling-rounds. smp.round.create is
 * re-checked here so direct POSTs to the action cannot create (R-FE-3). The
 * Idempotency-Key is generated client-side once per logical submission; the
 * create endpoint is NOT [Idempotent] (only costing is), so a lost-response
 * retry re-executes the POST — bounded by the unique-code 422, not a replay
 * contract. Creates carry no revision guard (R-FE-6). Success navigates to
 * the detail page:
 * redirect() unwinds via a thrown sentinel, so it sits outside the try.
 */
export async function createSamplingRound(
  lang: Lang,
  _prevState: SamplingActionState,
  formData: FormData,
): Promise<SamplingActionState> {
  if (!(await can("smp.round.create"))) {
    return { status: "error", message: getDict(lang).sampling.errors.generic };
  }

  let payload: SamplingRoundCreateRequest;
  try {
    payload = JSON.parse(String(formData.get("payload"))) as SamplingRoundCreateRequest;
  } catch {
    return { status: "error", message: getDict(lang).sampling.errors.network };
  }

  // Binding backstop: an empty style version fails the JSON Guid bind as a bare
  // 400 (no VALIDATION_FAILED) — surface it as the per-field required error.
  if (!payload.styleVersionId) {
    return { status: "error", fieldErrors: { styleVersionId: [getDict(lang).sampling.errors.required] } };
  }

  let newId: string;
  try {
    const { data } = await apiFetch<SamplingRoundDto>("/smp/sampling-rounds", {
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
      const t = getDict(lang).sampling.errors;
      if (e.code === "SMP_ROUND_CODE_TAKEN") {
        return { status: "error", fieldErrors: { code: [t.codeTaken] } };
      }
      if (e.code === "STYLE_VERSION_NOT_APPROVED") {
        return { status: "error", message: t.styleVersionNotApproved };
      }
      // Unknown (or other-tenant) style version — the only 404 the create endpoint emits.
      if (e.code === "NOT_FOUND") {
        return { status: "error", message: t.styleVersionNotFound };
      }
      // Junk roundType / missing fields land here as per-field messages.
      if (e.code === "VALIDATION_FAILED") {
        return { status: "error", message: t.validationFailed, fieldErrors: e.fieldErrors };
      }
      return { status: "error", message: t.generic };
    }
    return { status: "error", message: getDict(lang).sampling.errors.network };
  }

  redirect(`/${lang}/sampling/${newId}`);
}

/**
 * Sends a Draft round via POST /smp/sampling-rounds/{id}/send (no body).
 * smp.round.edit is re-checked here so a direct POST to the action cannot send
 * (R-FE-3). No expectedRevision anywhere (R-FE-6): a concurrent update lands as
 * the 409 SMP_ROUND_REVISION_CONFLICT refresh banner instead. The endpoint is
 * not [Idempotent] (decisions and send are xmin-guarded only, R-SMP-5), so no
 * Idempotency-Key is sent. Success redirects back to the detail page, where
 * the status badge flips.
 */
export async function sendSamplingRound(lang: Lang, id: string): Promise<SamplingActionState> {
  if (!(await can("smp.round.edit"))) {
    return { status: "error", message: getDict(lang).sampling.errors.generic };
  }
  try {
    await apiFetch(`/smp/sampling-rounds/${id}/send`, { method: "POST" });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).sampling.errors;
      if (e.code === "INVALID_STATE") return { status: "error", message: t.invalidState };
      if (e.code === "MAKER_CHECKER_VIOLATION") return { status: "error", message: t.makerChecker };
      if (e.code === "SMP_ROUND_REVISION_CONFLICT") return { status: "conflict", conflict: true };
      return { status: "error", message: t.generic };
    }
    return { status: "error", message: getDict(lang).sampling.errors.network };
  }
  redirect(`/${lang}/sampling/${id}`);
}

/**
 * Approves a Sent round via POST /smp/sampling-rounds/{id}/approve (no body).
 * smp.round.approve is re-checked here (R-FE-3); same no-revision-guard ruling
 * (R-FE-6) and no-Idempotency-Key note as send. Success redirects back to the
 * detail page.
 */
export async function approveSamplingRound(lang: Lang, id: string): Promise<SamplingActionState> {
  if (!(await can("smp.round.approve"))) {
    return { status: "error", message: getDict(lang).sampling.errors.generic };
  }
  try {
    await apiFetch(`/smp/sampling-rounds/${id}/approve`, { method: "POST" });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).sampling.errors;
      if (e.code === "INVALID_STATE") return { status: "error", message: t.invalidState };
      if (e.code === "MAKER_CHECKER_VIOLATION") return { status: "error", message: t.makerChecker };
      if (e.code === "SMP_ROUND_REVISION_CONFLICT") return { status: "conflict", conflict: true };
      return { status: "error", message: t.generic };
    }
    return { status: "error", message: getDict(lang).sampling.errors.network };
  }
  redirect(`/${lang}/sampling/${id}`);
}

/**
 * Rejects a Sent round via POST /smp/sampling-rounds/{id}/reject with the
 * mandatory reason. The reason is required twice (R-FE-3 discipline): the
 * client panel blocks an empty submit before this action runs, and this
 * re-check is the direct-call backstop; the API's own VALIDATION_FAILED
 * (`errors.reason`) maps back onto the field. smp.round.approve is re-checked
 * here. Success redirects back to the detail page, where the reason callout
 * shows.
 */
export async function rejectSamplingRound(lang: Lang, id: string, reason: string): Promise<SamplingActionState> {
  if (!(await can("smp.round.approve"))) {
    return { status: "error", message: getDict(lang).sampling.errors.generic };
  }
  const trimmed = reason.trim();
  if (!trimmed) {
    return { status: "error", fieldErrors: { reason: [getDict(lang).sampling.errors.reasonRequired] } };
  }
  try {
    await apiFetch(`/smp/sampling-rounds/${id}/reject`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ reason: trimmed } satisfies SamplingRoundRejectRequest),
    });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).sampling.errors;
      if (e.code === "INVALID_STATE") return { status: "error", message: t.invalidState };
      if (e.code === "MAKER_CHECKER_VIOLATION") return { status: "error", message: t.makerChecker };
      if (e.code === "SMP_ROUND_REVISION_CONFLICT") return { status: "conflict", conflict: true };
      // Empty reason reaching the API: the field message goes back under the textarea.
      if (e.code === "VALIDATION_FAILED") return { status: "error", message: t.reasonRequired, fieldErrors: e.fieldErrors };
      return { status: "error", message: t.generic };
    }
    return { status: "error", message: getDict(lang).sampling.errors.network };
  }
  redirect(`/${lang}/sampling/${id}`);
}
