"use client";

import { useActionState } from "react";
import { AlertIcon } from "@/components/icons";
import { updateTenantSettingsAction, type TenantSettingsFormState } from "@/lib/actions/invites";
import type { Dict, Lang } from "@/lib/i18n/getDict";

const CONTROL =
  "h-10 w-full rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

const INITIAL: TenantSettingsFormState = { status: "idle" };

export type TenantSettingsInitial = {
  name: string;
  defaultLocale: string;
  requireMakerChecker: boolean;
};

/**
 * Tenant settings card (org.settings.manage — the page renders it only for
 * permitted users; the action re-checks). Saves name, default locale and the
 * maker-checker flag via PUT /org/tenants/current, then refresh()es the page.
 */
export function TenantSettingsCard({
  lang,
  dict,
  initial,
}: {
  lang: Lang;
  dict: Dict;
  initial: TenantSettingsInitial;
}) {
  const t = dict.account.tenantSettings;
  const [state, formAction, pending] = useActionState(
    updateTenantSettingsAction.bind(null, lang),
    INITIAL,
  );

  const fieldError = (field: string) => state.fieldErrors?.[field]?.[0];
  const describedBy = (field: string, id: string) => (fieldError(field) ? id : undefined);

  return (
    <section className="rounded-lg border border-border bg-card p-6">
      <h2 className="text-base font-semibold">{t.title}</h2>
      <p className="mt-1 text-xs text-sidebar-foreground">{t.description}</p>
      {state.status === "saved" && state.message && (
        <p role="status" className="mt-3 rounded-lg bg-lightsuccess p-4 text-sm font-medium text-success">
          {state.message}
        </p>
      )}
      {state.status === "error" && state.message && (
        <div role="alert" className="mt-3 flex gap-3 rounded-lg bg-lighterror p-4">
          <span aria-hidden="true" className="mt-0.5 text-error">
            <AlertIcon />
          </span>
          <p className="min-w-0 text-sm">{state.message}</p>
        </div>
      )}
      <form action={formAction} className="mt-4 flex flex-col gap-4" noValidate>
        <div>
          <label htmlFor="tenant-name" className="text-sm font-medium">
            {t.name.label}
          </label>
          <input
            id="tenant-name"
            name="name"
            type="text"
            required
            maxLength={80}
            autoComplete="off"
            defaultValue={state.values?.name ?? initial.name}
            aria-invalid={fieldError("name") ? true : undefined}
            aria-describedby={describedBy("name", "tenant-name-error")}
            className={`mt-1.5 ${CONTROL}`}
          />
          {/* Field messages arrive localized from the action (lib/fieldErrors): the API's
              own wording is English and must never reach a bn screen. */}
          {fieldError("name") && (
            <p id="tenant-name-error" className="mt-1 text-xs text-error">
              {fieldError("name")}
            </p>
          )}
        </div>
        <div>
          <label htmlFor="tenant-locale" className="text-sm font-medium">
            {t.locale.label}
          </label>
          <select
            id="tenant-locale"
            name="defaultLocale"
            defaultValue={state.values?.defaultLocale ?? initial.defaultLocale}
            aria-invalid={fieldError("defaultLocale") ? true : undefined}
            aria-describedby={describedBy("defaultLocale", "tenant-locale-error")}
            className={`mt-1.5 ${CONTROL}`}
          >
            <option value="en">{t.locale.en}</option>
            <option value="bn">{t.locale.bn}</option>
          </select>
          {fieldError("defaultLocale") && (
            <p id="tenant-locale-error" className="mt-1 text-xs text-error">
              {fieldError("defaultLocale")}
            </p>
          )}
        </div>
        <div>
          <label htmlFor="tenant-mc" className="flex items-center gap-1.5 text-sm font-medium">
            <input
              id="tenant-mc"
              type="checkbox"
              name="requireMakerChecker"
              defaultChecked={state.values?.requireMakerChecker ?? initial.requireMakerChecker}
              className="size-4 accent-[var(--color-primary)]"
            />
            {t.makerChecker}
          </label>
          <p className="mt-0.5 text-xs text-sidebar-foreground">{t.makerCheckerHint}</p>
        </div>
        <div className="mt-2 flex items-center justify-end">
          <button
            type="submit"
            disabled={pending}
            className="flex h-10 items-center justify-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {pending ? t.saving : t.save}
          </button>
        </div>
      </form>
    </section>
  );
}
