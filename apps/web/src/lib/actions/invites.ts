"use server";

import { refresh } from "next/cache";
import { ApiError, apiFetch } from "@/lib/api";
import { inviteFieldErrors, tenantSettingsFieldErrors } from "@/lib/fieldErrors";
import { isGuid } from "@/lib/guid";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";

/**
 * Invites / email-verification / tenant-settings actions (spec 2026-12-08).
 * Union of the Task 4 (users-screen invites) and Task 5 (account cards) action
 * sets. House pattern as users.ts: apiFetch with the Bearer cookie, the perm
 * re-checked per action (resend is self-gated: any authenticated user, own
 * account; tenant settings need org.settings.manage) so direct POSTs to the
 * actions cannot write — the API is the real gate. Creates carry a fresh
 * Idempotency-Key; actions return a state for useActionState and refresh()
 * the page on success, mirroring the users actions.
 */

// ── Task 4: users-screen invites ─────────────────────────────────────────────

export type InviteFormState = {
  status: "idle" | "error" | "created";
  message?: string;
  fieldErrors?: Record<string, string[]>;
  /** The submitted values, echoed back so a failed create re-renders with every field intact. */
  values?: { email: string; roleCodes: string[] };
  /** Dev-mode one-time accept link, present only in the created state. */
  acceptUrl?: string;
};

export type InviteActionResult = { code: string };

type InviteCreatedDto = { inviteId: string; email: string; expiresAtUtc: string; acceptUrl: string };
type InviteDto = {
  inviteId: string;
  email: string;
  roleCodes: string[];
  expiresAtUtc: string;
  createdAtUtc: string;
};

export async function createInviteAction(
  lang: Lang,
  _prevState: InviteFormState,
  formData: FormData,
): Promise<InviteFormState> {
  const values = {
    email: String(formData.get("email") ?? ""),
    roleCodes: formData.getAll("roleCodes").map(String),
  };

  if (!(await can("iam.user.manage"))) {
    return { status: "error", message: getDict(lang).users.errors.generic, values };
  }
  try {
    const created = await apiFetch<InviteCreatedDto>("/iam/invites", {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "Idempotency-Key": crypto.randomUUID(),
      },
      body: JSON.stringify({ email: values.email, roleCodes: values.roleCodes }),
    });
    refresh(); // the pending list re-renders with the new invite
    return { status: "created", acceptUrl: created.data.acceptUrl, values };
  } catch (e) {
    if (e instanceof ApiError) {
      const users = getDict(lang).users;
      return {
        status: "error",
        message: e.code === "VALIDATION_FAILED" ? users.errors.validationFailed : users.errors.generic,
        // The API's field messages are English prose — the card shows dict text only.
        fieldErrors: inviteFieldErrors(e.fieldErrors, users, values),
        values,
      };
    }
    return { status: "error", message: getDict(lang).users.errors.network, values };
  }
}

export async function revokeInviteAction(inviteId: string): Promise<InviteActionResult> {
  // The id is built into the API path and a direct action POST can send any string.
  if (!isGuid(inviteId)) return { code: "NOT_FOUND" };
  if (!(await can("iam.user.manage"))) return { code: "PERMISSION_DENIED" };
  try {
    await apiFetch<InviteDto>(`/iam/invites/${inviteId}/revoke`, {
      method: "POST",
      headers: {
        "Idempotency-Key": crypto.randomUUID(),
      },
    });
  } catch (e) {
    if (e instanceof ApiError) return { code: e.code };
    return { code: "NETWORK" };
  }
  refresh();
  return { code: "OK" };
}

// ── Task 5: account cards ────────────────────────────────────────────────────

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
        // The API's field messages are English prose — the card shows dict text only.
        fieldErrors: tenantSettingsFieldErrors(e.fieldErrors, t),
        values,
      };
    }
    return { status: "error", message: t.errors.network, values };
  }

  refresh();
  return { status: "saved", message: t.saved };
}
