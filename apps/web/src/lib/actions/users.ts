"use server";

import { refresh } from "next/cache";
import { redirect } from "next/navigation";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";

/**
 * Users admin actions (wave 1). Reads need iam.user.read, writes iam.user.manage —
 * both re-checked here so direct POSTs to the actions cannot write (the API is
 * the real gate). Non-navigating mutations return a result code and refresh()
 * the page, mirroring the styles approve action. A fresh Idempotency-Key per
 * call blocks double-click duplicates; the server's unique email index
 * (EMAIL_TAKEN) is the duplicate-write backstop.
 */

export type UsersActionResult = { code: string };

export type UserFormState = {
  status: "idle" | "error";
  message?: string;
  fieldErrors?: Record<string, string[]>;
  /** The submitted values, echoed back so a failed create re-renders with every field intact. */
  values?: { email: string; displayName: string; password: string; roleCodes: string[] };
};

type UserDto = { id: string; email: string; displayName: string; isActive: boolean; roles: string[] };

export async function createUserAction(
  lang: Lang,
  _prevState: UserFormState,
  formData: FormData,
): Promise<UserFormState> {
  const values = {
    email: String(formData.get("email") ?? ""),
    displayName: String(formData.get("displayName") ?? ""),
    password: String(formData.get("password") ?? ""),
    roleCodes: formData.getAll("roleCodes").map(String),
  };

  if (!(await can("iam.user.manage"))) {
    return { status: "error", message: getDict(lang).users.errors.generic, values };
  }
  try {
    await apiFetch<UserDto>("/iam/users", {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "Idempotency-Key": crypto.randomUUID(),
      },
      body: JSON.stringify({
        email: formData.get("email"),
        displayName: formData.get("displayName"),
        password: formData.get("password"),
        roleCodes: values.roleCodes,
      }),
    });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).users.errors;
      if (e.code === "EMAIL_TAKEN") {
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

  redirect(`/${lang}/users`);
}

export async function setUserStatusAction(userId: string, isActive: boolean): Promise<UsersActionResult> {
  if (!(await can("iam.user.manage"))) return { code: "PERMISSION_DENIED" };
  try {
    await apiFetch<UserDto>(`/iam/users/${userId}/status`, {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "Idempotency-Key": crypto.randomUUID(),
      },
      body: JSON.stringify({ isActive }),
    });
  } catch (e) {
    if (e instanceof ApiError) return { code: e.code };
    return { code: "NETWORK" };
  }
  refresh();
  return { code: "OK" };
}

export async function setUserRolesAction(userId: string, roleCodes: string[]): Promise<UsersActionResult> {
  if (!(await can("iam.user.manage"))) return { code: "PERMISSION_DENIED" };
  try {
    await apiFetch<UserDto>(`/iam/users/${userId}/roles`, {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "Idempotency-Key": crypto.randomUUID(),
      },
      body: JSON.stringify({ roleCodes }),
    });
  } catch (e) {
    if (e instanceof ApiError) return { code: e.code };
    return { code: "NETWORK" };
  }
  refresh();
  return { code: "OK" };
}
