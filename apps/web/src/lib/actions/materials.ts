"use server";

import { redirect } from "next/navigation";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";

export type MaterialFormState = {
  status: "idle" | "error";
  /** Banner-level message (network / unexpected failures). */
  message?: string;
  /** Field-keyed messages (VALIDATION_FAILED, plus DUPLICATE_CODE mapped onto `code`). */
  fieldErrors?: Record<string, string[]>;
  /** The submitted values, echoed back so a failed create re-renders with every field intact. */
  values?: { code: string; name: string; category: string; baseUomCode: string };
};

/**
 * Creates a material via POST /pdm/materials. pdm.material.create is re-checked
 * here so direct POSTs to the action cannot create. A fresh Idempotency-Key per
 * submit guards double-clicks; the server's unique code index (DUPLICATE_CODE)
 * is the duplicate-write backstop. Success navigates to the list: redirect()
 * unwinds via a thrown sentinel, so the call sits outside the try below.
 */
export async function createMaterial(
  lang: Lang,
  _prevState: MaterialFormState,
  formData: FormData,
): Promise<MaterialFormState> {
  const values = {
    code: String(formData.get("code") ?? ""),
    name: String(formData.get("name") ?? ""),
    category: String(formData.get("category") ?? ""),
    baseUomCode: String(formData.get("baseUomCode") ?? ""),
  };

  if (!(await can("pdm.material.create"))) {
    return { status: "error", message: getDict(lang).materials.errors.generic, values };
  }

  try {
    await apiFetch("/pdm/materials", {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "Idempotency-Key": crypto.randomUUID(),
      },
      body: JSON.stringify({
        code: formData.get("code"),
        name: formData.get("name"),
        category: String(formData.get("category") ?? "").trim() || null,
        baseUomCode: formData.get("baseUomCode"),
      }),
    });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).materials.errors;
      if (e.code === "DUPLICATE_CODE") {
        return { status: "error", fieldErrors: { code: [t.codeTaken] }, values };
      }
      return {
        status: "error",
        message: e.code === "VALIDATION_FAILED" ? t.validationFailed : t.generic,
        fieldErrors: e.fieldErrors,
        values,
      };
    }
    return { status: "error", message: getDict(lang).materials.errors.network, values };
  }

  redirect(`/${lang}/materials`);
}
