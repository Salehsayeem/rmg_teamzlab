"use server";

import { redirect } from "next/navigation";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";
import type { SamplingRoundCreateRequest, SamplingRoundDto } from "@/lib/sampling";

export type SamplingActionState = {
  status: "idle" | "error";
  /** Banner-level message (network / unexpected / business-rule failures). */
  message?: string;
  /** Field-keyed messages (VALIDATION_FAILED / SMP_ROUND_CODE_TAKEN). */
  fieldErrors?: Record<string, string[]>;
};

/** A plausible uuid (the IdempotencyFilter keys on it; junk falls back to a fresh one). */
const UUIDISH = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const idemKey = (value: unknown) =>
  typeof value === "string" && UUIDISH.test(value) ? value : crypto.randomUUID();

/**
 * Creates a sampling round via POST /smp/sampling-rounds. smp.round.create is
 * re-checked here so direct POSTs to the action cannot create (R-FE-3). The
 * Idempotency-Key is generated client-side once per logical submission (the
 * form's hidden field regenerates it only when the payload changes); creates
 * carry no revision guard (R-FE-6). Success navigates to the detail page:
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
