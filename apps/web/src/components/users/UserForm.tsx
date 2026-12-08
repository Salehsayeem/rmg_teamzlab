"use client";

import { useActionState } from "react";
import Link from "next/link";
import { AlertIcon } from "@/components/icons";
import { createUserAction, type UserFormState } from "@/lib/actions/users";
import type { Dict, Lang } from "@/lib/i18n/getDict";

const CONTROL =
  "h-10 w-full rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

const INITIAL: UserFormState = { status: "idle" };

export function UserForm({
  lang,
  dict,
  roles,
}: {
  lang: Lang;
  dict: Dict;
  roles: { id: string; code: string }[];
}) {
  const t = dict.users;
  const [state, formAction, pending] = useActionState(createUserAction.bind(null, lang), INITIAL);

  const fieldError = (field: string) => state.fieldErrors?.[field]?.[0];
  const describedBy = (field: string, id: string) => (fieldError(field) ? id : undefined);

  return (
    <section className="rounded-lg border border-border bg-card p-6">
      {state.status === "error" && state.message && (
        <div role="alert" className="mb-4 flex gap-3 rounded-lg bg-lighterror p-4">
          <span aria-hidden="true" className="mt-0.5 text-error">
            <AlertIcon />
          </span>
          <div className="min-w-0 text-sm">
            <p className="font-medium">{state.message}</p>
          </div>
        </div>
      )}
      <form action={formAction} className="flex flex-col gap-4" noValidate>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <div>
            <label htmlFor="user-email" className="text-sm font-medium">
              {t.form.email}
            </label>
            <input
              id="user-email"
              name="email"
              type="email"
              required
              autoComplete="off"
              defaultValue={state.values?.email ?? ""}
              placeholder={t.form.emailPlaceholder}
              aria-invalid={fieldError("email") ? true : undefined}
              aria-describedby={describedBy("email", "user-email-error")}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("email") && (
              <p id="user-email-error" className="mt-1 text-xs text-error">
                {fieldError("email")}
              </p>
            )}
          </div>
          <div>
            <label htmlFor="user-name" className="text-sm font-medium">
              {t.form.name}
            </label>
            <input
              id="user-name"
              name="displayName"
              type="text"
              required
              autoComplete="off"
              defaultValue={state.values?.displayName ?? ""}
              placeholder={t.form.namePlaceholder}
              aria-invalid={fieldError("displayName") ? true : undefined}
              aria-describedby={describedBy("displayName", "user-name-error")}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("displayName") && (
              <p id="user-name-error" className="mt-1 text-xs text-error">
                {fieldError("displayName")}
              </p>
            )}
          </div>
          <div>
            <label htmlFor="user-password" className="text-sm font-medium">
              {t.form.password}
            </label>
            <input
              id="user-password"
              name="password"
              type="password"
              required
              autoComplete="new-password"
              defaultValue={state.values?.password ?? ""}
              placeholder={t.form.passwordPlaceholder}
              aria-invalid={fieldError("password") ? true : undefined}
              aria-describedby={describedBy("password", "user-password-error")}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("password") && (
              <p id="user-password-error" className="mt-1 text-xs text-error">
                {fieldError("password")}
              </p>
            )}
          </div>
          <div>
            <p className="text-sm font-medium">{t.form.roles}</p>
            <p className="mt-0.5 text-xs text-sidebar-foreground">{t.form.rolesHint}</p>
            <fieldset className="mt-2 flex flex-wrap gap-x-4 gap-y-2">
              <legend className="sr-only">{t.form.roles}</legend>
              {roles.map((role) => (
                <label key={role.id} className="flex items-center gap-1.5 text-sm">
                  <input
                    type="checkbox"
                    name="roleCodes"
                    value={role.code}
                    defaultChecked={state.values?.roleCodes.includes(role.code) ?? false}
                    className="size-4 accent-[var(--color-primary)]"
                  />
                  {role.code}
                </label>
              ))}
            </fieldset>
          </div>
        </div>
        <div className="mt-2 flex items-center justify-end gap-2">
          <Link
            href={`/${lang}/users`}
            className="flex h-10 items-center rounded-lg border border-border px-4 text-sm font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {t.form.cancel}
          </Link>
          <button
            type="submit"
            disabled={pending}
            className="flex h-10 items-center justify-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {pending ? t.form.submitting : t.form.submit}
          </button>
        </div>
      </form>
    </section>
  );
}
