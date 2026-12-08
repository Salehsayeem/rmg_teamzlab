"use server";

import { refresh } from "next/cache";
import { redirect } from "next/navigation";
import { apiFetch, ApiError } from "@/lib/api";
import { getPerms } from "@/lib/auth";
import { getDict, type Lang } from "@/lib/i18n/getDict";
import type { StyleActionResult, StyleDto } from "@/lib/pdm";

/**
 * Style command actions (Task 20). Both POSTs carry a fresh Idempotency-Key per
 * invocation — that blocks accidental double-click duplicates (the UI buttons
 * guard on pending), but a genuine retry after a lost response is a NEW key, so
 * it is not a replay; the server's unique style-code index (STYLE_CODE_TAKEN)
 * is the backstop that makes the duplicate write fail. The web re-checks the
 * permission claim before calling the API (the API is the real gate; this only
 * avoids doomed round trips and gives the client a localizable code).
 */

export async function createStyleAction(lang: Lang, formData: FormData): Promise<StyleActionResult> {
  if (!(await getPerms()).includes("pdm.style.create")) return { code: "PERMISSION_DENIED" };

  // Trust boundary: FormData is untrusted — a crafted variants string must not
  // throw out of the action.
  let variants: { colorCode: string; sizeCode: string }[];
  try {
    variants = JSON.parse(String(formData.get("variants") ?? "[]"));
  } catch {
    return {
      code: "INVALID_VARIANTS",
      fields: { variants: [getDict(lang).styles.form.variantsInvalid] },
    };
  }
  if (!Array.isArray(variants)) {
    return {
      code: "INVALID_VARIANTS",
      fields: { variants: [getDict(lang).styles.form.variantsInvalid] },
    };
  }

  let created: StyleDto;
  try {
    ({ data: created } = await apiFetch<StyleDto>("/pdm/styles", {
      method: "POST",
      headers: { "Content-Type": "application/json", "Idempotency-Key": crypto.randomUUID() },
      body: JSON.stringify({
        code: formData.get("code"),
        name: formData.get("name"),
        season: formData.get("season") || null,
        category: formData.get("category") || null,
        buyerId: formData.get("buyerId"),
        variants,
      }),
    }));
  } catch (error) {
    if (error instanceof ApiError) {
      return { code: error.code, errors: error.errors, fields: error.fields };
    }
    return { code: "NETWORK" };
  }

  // redirect() throws NEXT_REDIRECT — outside the catch so it isn't swallowed.
  redirect(`/${lang}/styles/${created.id}`);
}

export async function updateStyleAction(
  lang: Lang,
  id: string,
  formData: FormData,
): Promise<StyleActionResult> {
  if (!(await getPerms()).includes("pdm.style.edit")) return { code: "PERMISSION_DENIED" };

  try {
    await apiFetch<StyleDto>(`/pdm/styles/${id}`, {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        name: formData.get("name"),
        buyerId: formData.get("buyerId"),
        expectedRevision: Number(formData.get("expectedRevision")),
      }),
    });
  } catch (error) {
    if (error instanceof ApiError) {
      // Optimistic-concurrency loss: point the banner at the revision to refresh to.
      if (error.status === 409 && error.code === "STYLE_REVISION_CONFLICT") {
        try {
          const { data: fresh } = await apiFetch<StyleDto>(`/pdm/styles/${id}`);
          refresh();
          return { code: error.code, conflictRevision: fresh.revision };
        } catch {
          return { code: error.code };
        }
      }
      return { code: error.code, errors: error.errors, fields: error.fields };
    }
    return { code: "NETWORK" };
  }

  redirect(`/${lang}/styles/${id}`);
}

export async function approveStyleAction(id: string): Promise<StyleActionResult> {  if (!(await getPerms()).includes("pdm.style.approve")) return { code: "PERMISSION_DENIED" };

  try {
    await apiFetch<StyleDto>(`/pdm/styles/${id}/approve`, {
      method: "POST",
      headers: { "Idempotency-Key": crypto.randomUUID() },
    });
  } catch (error) {
    if (error instanceof ApiError) {
      // Optimistic-concurrency loss: re-read the style so the banner can point
      // at the revision to refresh to; refresh() brings the page up to date.
      if (error.status === 409 && error.code === "STYLE_REVISION_CONFLICT") {
        try {
          const { data: fresh } = await apiFetch<StyleDto>(`/pdm/styles/${id}`);
          refresh();
          return { code: error.code, conflictRevision: fresh.revision };
        } catch {
          return { code: error.code };
        }
      }
      return { code: error.code, errors: error.errors, fields: error.fields };
    }
    return { code: "NETWORK" };
  }

  refresh();
  return { code: "OK" };
}
