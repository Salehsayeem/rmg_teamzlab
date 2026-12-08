"use server";

import { redirect } from "next/navigation";
import { ApiError, apiFetch } from "@/lib/api";
import { can } from "@/lib/perm";
import { getDict, type Lang } from "@/lib/i18n/getDict";

export type BuyerFormState = {
  status: "idle" | "error" | "conflict";
  /** Banner-level message (network / unexpected failures). */
  message?: string;
  /** Field-keyed messages (VALIDATION_FAILED's errors object, plus BUYER_CODE_TAKEN mapped onto `code`). */
  fieldErrors?: Record<string, string[]>;
  /** 409 BUYER_REVISION_CONFLICT — the banner gains a reload-to-latest affordance. */
  conflict?: boolean;
  /** The submitted values, echoed back so a failed create re-renders with every field intact. */
  values?: {
    code: string;
    name: string;
    country: string;
    currency: string;
    contacts: { name: string; email: string; phone: string }[];
  };
};

/**
 * Creates a buyer via POST /ord/buyers. ord.buyer.create is re-checked here so
 * direct POSTs to the action cannot create. Each submit sends a fresh
 * Idempotency-Key — that blocks accidental double-click duplicates (the submit
 * button guards on pending), but a genuine retry after a lost response is a NEW
 * key, so it is not a replay; the server's unique buyer-code index
 * (BUYER_CODE_TAKEN) is the backstop that makes the duplicate write fail.
 * Success navigates to the detail page: redirect() unwinds via a thrown
 * sentinel, so the call sits outside the try below on purpose.
 */
export async function createBuyer(
  lang: Lang,
  _prevState: BuyerFormState,
  formData: FormData,
): Promise<BuyerFormState> {
  const values = {
    code: String(formData.get("code") ?? ""),
    name: String(formData.get("name") ?? ""),
    country: String(formData.get("country") ?? ""),
    currency: String(formData.get("currency") ?? ""),
    contacts: formData.getAll("contactName").map((n, i) => ({
      name: String(n),
      email: String(formData.getAll("contactEmail")[i] ?? ""),
      phone: String(formData.getAll("contactPhone")[i] ?? ""),
    })),
  };

  if (!(await can("ord.buyer.create"))) {
    return { status: "error", message: getDict(lang).buyers.errors.generic, values };
  }

  const contacts = values.contacts.filter((c) => c.name !== "" || c.email !== "" || c.phone !== "");

  let newId: string;
  try {
    const { data } = await apiFetch<{ id: string }>("/ord/buyers", {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "Idempotency-Key": crypto.randomUUID(),
      },
      body: JSON.stringify({
        code: formData.get("code"),
        name: formData.get("name"),
        country: formData.get("country"),
        currency: formData.get("currency"),
        contacts,
      }),
    });
    newId = data.id;
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).buyers.errors;
      if (e.code === "BUYER_CODE_TAKEN") {
        return { status: "error", fieldErrors: { code: [t.codeTaken] }, values };
      }
      return {
        status: "error",
        message: e.code === "VALIDATION_FAILED" ? t.validationFailed : t.generic,
        fieldErrors: e.fieldErrors,
        values,
      };
    }
    return { status: "error", message: getDict(lang).buyers.errors.network, values };
  }

  redirect(`/${lang}/buyers/${newId}`);
}

/**
 * Updates a buyer via PUT /ord/buyers/{id} (edit screen). ord.buyer.manage is
 * re-checked here so direct POSTs to the action cannot write. The submitted
 * values echo back on every failure so the form keeps everything the user
 * typed; a 409 conflict renders the reload banner and keeps the values too.
 * Success navigates back to the detail page: redirect() unwinds via a thrown
 * sentinel, so the call sits outside the try below on purpose.
 */
export async function updateBuyer(
  lang: Lang,
  id: string,
  _prevState: BuyerFormState,
  formData: FormData,
): Promise<BuyerFormState> {
  const values = {
    code: "",
    name: String(formData.get("name") ?? ""),
    country: String(formData.get("country") ?? ""),
    currency: String(formData.get("currency") ?? ""),
    contacts: formData.getAll("contactName").map((n, i) => ({
      name: String(n),
      email: String(formData.getAll("contactEmail")[i] ?? ""),
      phone: String(formData.getAll("contactPhone")[i] ?? ""),
    })),
  };

  if (!(await can("ord.buyer.manage"))) {
    return { status: "error", message: getDict(lang).buyers.errors.generic, values };
  }

  const contacts = values.contacts.filter((c) => c.name !== "" || c.email !== "" || c.phone !== "");
  try {
    await apiFetch(`/ord/buyers/${id}`, {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        name: values.name,
        country: values.country,
        currency: values.currency,
        contacts,
        expectedRevision: Number(formData.get("expectedRevision")),
      }),
    });
  } catch (e) {
    if (e instanceof ApiError) {
      const t = getDict(lang).buyers.errors;
      if (e.status === 409) {
        return { status: "conflict", message: t.revisionConflict, conflict: true, values };
      }
      return {
        status: "error",
        message: e.code === "VALIDATION_FAILED" ? t.validationFailed : t.generic,
        fieldErrors: e.fieldErrors,
        values,
      };
    }
    return { status: "error", message: getDict(lang).buyers.errors.network, values };
  }

  redirect(`/${lang}/buyers/${id}`);
}
