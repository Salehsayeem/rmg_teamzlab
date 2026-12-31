"use client";

import { useActionState, useState, useTransition } from "react";
import {
  createInviteAction,
  revokeInviteAction,
  type InviteActionResult,
  type InviteFormState,
} from "@/lib/actions/invites";
import type { Dict, Lang } from "@/lib/i18n/getDict";

/** InviteDto as the API returns it (src/Modules/Identity/Contracts/IamDtos.cs). */
export type InviteRow = {
  inviteId: string;
  email: string;
  roleCodes: string[];
  expiresAtUtc: string;
  createdAtUtc: string;
};

const CONTROL =
  "h-10 w-full rounded-lg border border-input bg-background px-3 text-sm text-foreground placeholder:text-sidebar-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

const INITIAL: InviteFormState = { status: "idle" };

export function InvitesCard({
  lang,
  dict,
  invites,
  roles,
}: {
  lang: Lang;
  dict: Dict;
  invites: InviteRow[];
  roles: { id: string; code: string }[];
}) {
  const t = dict.users;
  const [state, formAction, sending] = useActionState(createInviteAction.bind(null, lang), INITIAL);
  const [pending, startTransition] = useTransition();
  const [alert, setAlert] = useState<string | null>(null);

  const revoke = (invite: InviteRow) =>
    startTransition(async () => {
      const result: InviteActionResult = await revokeInviteAction(invite.inviteId);
      setAlert(result.code === "OK" ? null : t.errors.generic);
    });

  const fieldError = (field: string) => state.fieldErrors?.[field]?.[0];
  const describedBy = (field: string, id: string) => (fieldError(field) ? id : undefined);
  const dateFmt = new Intl.DateTimeFormat(lang === "bn" ? "bn-BD" : "en-GB", {
    day: "numeric",
    month: "short",
    year: "numeric",
    timeZone: "UTC",
  });

  return (
    <section aria-labelledby="invites-title" className="rounded-lg border border-border bg-card p-6">
      <h2 id="invites-title" className="text-base font-semibold">
        {t.invites.title}
      </h2>
      {alert && (
        <div role="alert" className="mt-4 rounded-lg bg-lighterror p-4 text-sm text-sidebar-foreground">
          {alert}
        </div>
      )}
      {state.status === "created" && state.acceptUrl && (
        <div role="status" className="mt-4 rounded-lg bg-lightsuccess p-4 text-sm">
          <p className="font-medium">{state.values?.email}</p>
          <p className="mt-0.5 text-sidebar-foreground">{t.invites.createdNote}</p>
          <input
            type="text"
            readOnly
            value={state.acceptUrl}
            onFocus={(e) => e.currentTarget.select()}
            aria-label={t.invites.title}
            className={`${CONTROL} mt-2 font-mono text-xs`}
          />
        </div>
      )}
      <form action={formAction} className="mt-4 flex flex-col gap-4" noValidate>
        {state.status === "error" && state.message && (
          <div role="alert" className="rounded-lg bg-lighterror p-4 text-sm text-sidebar-foreground">
            {state.message}
          </div>
        )}
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <div>
            <label htmlFor="invite-email" className="text-sm font-medium">
              {t.invites.email}
            </label>
            <input
              id="invite-email"
              name="email"
              type="email"
              required
              autoComplete="off"
              defaultValue={state.values?.email ?? ""}
              placeholder={t.form.emailPlaceholder}
              aria-invalid={fieldError("email") ? true : undefined}
              aria-describedby={describedBy("email", "invite-email-error")}
              className={`mt-1.5 ${CONTROL}`}
            />
            {fieldError("email") && (
              <p id="invite-email-error" className="mt-1 text-xs text-error">
                {fieldError("email")}
              </p>
            )}
          </div>
          <div>
            <p className="text-sm font-medium">{t.invites.roles}</p>
            <fieldset
              className="mt-2 flex flex-wrap gap-x-4 gap-y-2"
              aria-invalid={fieldError("roleCodes") ? true : undefined}
              aria-describedby={describedBy("roleCodes", "invite-role-codes-error")}
            >
              <legend className="sr-only">{t.invites.roles}</legend>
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
            {fieldError("roleCodes") && (
              <p id="invite-role-codes-error" className="mt-1 text-xs text-error">
                {fieldError("roleCodes")}
              </p>
            )}
          </div>
        </div>
        <div className="flex justify-end">
          <button
            type="submit"
            disabled={sending}
            className="flex h-10 items-center rounded-lg bg-primary px-4 text-sm font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
          >
            {sending ? t.form.submitting : t.invites.create}
          </button>
        </div>
      </form>
      <div className="mt-4 overflow-x-auto">
        {invites.length === 0 ? (
          <p className="text-sm text-sidebar-foreground">{t.invites.empty}</p>
        ) : (
          <table className="w-full min-w-[560px] border-collapse text-sm">
            <thead>
              <tr className="border-b border-border">
                <th scope="col" className="px-2 py-2 text-start font-medium">{t.invites.email}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{t.invites.roles}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{t.invites.expires}</th>
                <th scope="col" className="px-2 py-2 text-end font-medium">{t.table.actions}</th>
              </tr>
            </thead>
            <tbody>
              {invites.map((invite) => (
                <tr key={invite.inviteId} className="border-b border-border last:border-b-0">
                  <td className="px-2 py-2.5 font-medium">{invite.email}</td>
                  <td className="px-2 py-2.5">
                    <div className="flex flex-wrap items-center gap-1.5">
                      {invite.roleCodes.map((role) => (
                        <span
                          key={role}
                          className="inline-flex items-center rounded-full bg-muted px-2.5 py-1 text-xs font-medium text-sidebar-foreground"
                        >
                          {role}
                        </span>
                      ))}
                    </div>
                  </td>
                  <td className="px-2 py-2.5 text-sidebar-foreground">
                    {dateFmt.format(new Date(invite.expiresAtUtc))}
                  </td>
                  <td className="px-2 py-2.5 text-end">
                    <button
                      type="button"
                      disabled={pending}
                      onClick={() => revoke(invite)}
                      className="flex h-8 items-center rounded-lg border border-border px-3 text-xs font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                    >
                      {t.invites.revoke}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </section>
  );
}
