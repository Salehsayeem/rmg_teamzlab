"use server";

import { refresh } from "next/cache";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";

/**
 * Invite & email-verification actions (spec 2026-12-08). House pattern as
 * users.ts: apiFetch with the Bearer cookie, the perm re-checked per action
 * (the API is the real gate), a fresh Idempotency-Key on creates, and
 * useActionState/result shapes the screens can render directly.
 */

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
    return { status: "created", acceptUrl: created.data.acceptUrl };
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).users.errors;
      // The invite API rides EMAIL_TAKEN inside the email field's messages, unlike
      // user create where it is the problem code — map it to the dict string here.
      if (e.fieldErrors.email?.includes("EMAIL_TAKEN")) {
        return { status: "error", fieldErrors: { email: [t.emailTaken] }, values };
      }
      return {
        status: "error",
        message: e.code === "VALIDATION_FAILED" ? t.validationFailed : t.generic,
        fieldErrors: e.fieldErrors,
        values,
      };
    }
    return { status: "error", message: getDict(lang).users.errors.network, values };
  }
}

export async function revokeInviteAction(inviteId: string): Promise<InviteActionResult> {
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
