"use server";

import { refresh } from "next/cache";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";

/**
 * Invites / verification / tenant-settings actions (spec 2026-12-08). Writes
 * re-check permissions here (resend is self-gated: any authenticated user, own
 * account; tenant settings need org.settings.manage) so direct POSTs to the
 * actions cannot write — the API is the real gate. Actions return a state for
 * useActionState and refresh() the page on success, mirroring the users actions.
 */

export type VerificationState = {
  status: "idle" | "sent" | "already" | "error";
  message?: string;
  /** The one-time verify URL the API returns (dev mode) — rendered once, copyable. */
  verifyUrl?: string;
};

export type TenantSettingsFormState = {
  status: "idle" | "saved" | "error";
  message?: string;
  fieldErrors?: Record<string, string[]>;
  /** The submitted values, echoed back so a failed save re-renders with every field intact. */
  values?: { name: string; defaultLocale: string; requireMakerChecker: boolean };
};

export async function resendVerificationAction(
  lang: Lang,
  _prevState: VerificationState,
  _formData: FormData,
): Promise<VerificationState> {
  try {
    const { data } = await apiFetch<{ verifyUrl: string }>("/iam/verify/resend", {
      method: "POST",
      headers: { "Idempotency-Key": crypto.randomUUID() },
    });
    return { status: "sent", verifyUrl: data.verifyUrl };
  } catch (e) {
    if (e instanceof ApiError) {
      if (e.code === "ALREADY_VERIFIED") return { status: "already" };
      return { status: "error", message: getDict(lang).account.verification.errors.generic };
    }
    return { status: "error", message: getDict(lang).account.verification.errors.network };
  }
}

export async function updateTenantSettingsAction(
  lang: Lang,
  _prevState: TenantSettingsFormState,
  formData: FormData,
): Promise<TenantSettingsFormState> {
  const values = {
    name: String(formData.get("name") ?? ""),
    defaultLocale: String(formData.get("defaultLocale") ?? "en"),
    requireMakerChecker: formData.get("requireMakerChecker") === "on",
  };
  const t = getDict(lang).account.tenantSettings;

  if (!(await can("org.settings.manage"))) return { status: "error", message: t.errors.generic, values };
  try {
    await apiFetch("/org/tenants/current", {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(values),
    });
  } catch (e) {
    if (e instanceof ApiError) {
      return {
        status: "error",
        message: e.code === "VALIDATION_FAILED" ? t.errors.validationFailed : t.errors.generic,
        fieldErrors: e.fieldErrors,
        values,
      };
    }
    return { status: "error", message: t.errors.network, values };
  }

  refresh();
  return { status: "saved", message: t.saved };
}
