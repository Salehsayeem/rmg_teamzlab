"use client";

import { useState, useTransition } from "react";
import {
  setUserRolesAction,
  setUserStatusAction,
  type UsersActionResult,
} from "@/lib/actions/users";
import type { Dict } from "@/lib/i18n/getDict";

/** UserDto / RoleDto as the API returns them (src/Modules/Identity/Contracts/IamDtos.cs). */
export type UserRow = {
  id: string;
  email: string;
  displayName: string;
  isActive: boolean;
  roles: string[];
  /** emailVerified rider (spec 2026-12-08); optional so rows survive an API that omits it. */
  emailVerified?: boolean;
};
export type RoleRow = { id: string; code: string };

/** Action problem codes → users.errors dict keys (unmapped codes fall back to generic). */
const CODE_KEY: Record<string, string> = {
  SELF_DEACTIVATION: "selfDeactivation",
  ROLE_INVALID: "roleInvalid",
  VALIDATION_FAILED: "validationFailed",
  NETWORK: "network",
};

export function UsersTable({
  dict,
  users,
  roles,
  canManage,
}: {
  dict: Dict;
  users: UserRow[];
  roles: RoleRow[];
  canManage: boolean;
}) {
  const t = dict.users;
  const [pending, startTransition] = useTransition();
  const [alert, setAlert] = useState<{ email: string; message: string } | null>(null);
  const [editingRoles, setEditingRoles] = useState<string | null>(null);

  // `onDone` runs only after the action RESOLVED successfully — a caller that closes an
  // editor must not do so before the save landed, or a failure throws the user's edits away.
  const run = (fn: () => Promise<UsersActionResult>, email: string, onDone?: () => void) =>
    startTransition(async () => {
      let result: UsersActionResult;
      try {
        result = await fn();
      } catch {
        // The action call itself failed (request aborted) — no result code came back.
        result = { code: "NETWORK" };
      }
      if (result.code === "OK") {
        setAlert(null);
        onDone?.();
        return;
      }
      const key = CODE_KEY[result.code] ?? "generic";
      setAlert({ email, message: t.errors[key as keyof typeof t.errors] ?? t.errors.generic });
    });

  return (
    <div className="flex flex-col gap-4">
      {alert && (
        <div role="alert" className="rounded-lg bg-lighterror p-4 text-sm">
          <p className="font-medium">{alert.email}</p>
          <p className="text-sidebar-foreground">{alert.message}</p>
        </div>
      )}
      <section aria-labelledby="users-table-title" className="rounded-lg border border-border bg-card p-6">
        <h2 id="users-table-title" className="text-base font-semibold">
          {t.title}
        </h2>
        <div className="mt-4 overflow-x-auto">
          <table className="w-full min-w-[720px] border-collapse text-sm">
            <thead>
              <tr className="border-b border-border">
                <th scope="col" className="px-2 py-2 text-start font-medium">{t.table.email}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{t.table.name}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{t.table.roles}</th>
                <th scope="col" className="px-2 py-2 text-start font-medium">{t.table.status}</th>
                {canManage && <th scope="col" className="px-2 py-2 text-end font-medium">{t.table.actions}</th>}
              </tr>
            </thead>
            <tbody>
              {users.map((user) => (
                <tr key={user.id} className="border-b border-border last:border-b-0 align-top">
                  <td className="px-2 py-2.5 font-medium">
                    <div className="flex flex-col items-start gap-1">
                      {user.email}
                      <span
                        className={`inline-flex items-center rounded-full px-2.5 py-1 text-xs font-medium text-sidebar-foreground ${
                          user.emailVerified ? "bg-lightsuccess" : "bg-muted"
                        }`}
                      >
                        {user.emailVerified ? t.verified : t.unverified}
                      </span>
                    </div>
                  </td>
                  <td dir="auto" className="px-2 py-2.5 text-sidebar-foreground">{user.displayName}</td>
                  <td className="px-2 py-2.5">
                    <div className="flex flex-wrap items-center gap-1.5">
                      {user.roles.length === 0 ? (
                        <span className="text-sidebar-foreground">{t.noRoles}</span>
                      ) : (
                        user.roles.map((role) => (
                          <span
                            key={role}
                            className="inline-flex items-center rounded-full bg-muted px-2.5 py-1 text-xs font-medium text-sidebar-foreground"
                          >
                            {role}
                          </span>
                        ))
                      )}
                      {canManage && (
                        <button
                          type="button"
                          onClick={() => setEditingRoles(editingRoles === user.id ? null : user.id)}
                          aria-expanded={editingRoles === user.id}
                          className="inline-flex h-8 items-center rounded-lg border border-border px-3 text-xs font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                        >
                          {t.editRoles}
                        </button>
                      )}
                    </div>
                    {editingRoles === user.id && (
                      <form
                        className="mt-2 flex flex-wrap items-center gap-x-4 gap-y-2"
                        onSubmit={(e) => {
                          e.preventDefault();
                          const codes = new FormData(e.currentTarget).getAll("roleCodes").map(String);
                          // Closes only on success: a failed save keeps the editor open
                          // with the ticks intact, next to the alert, for a retry.
                          run(() => setUserRolesAction(user.id, codes), user.email, () => setEditingRoles(null));
                        }}
                      >
                        <fieldset className="flex flex-wrap gap-x-4 gap-y-2">
                          <legend className="sr-only">{t.table.roles}</legend>
                          {roles.map((role) => (
                            <label key={role.id} className="flex items-center gap-1.5 text-sm">
                              <input
                                type="checkbox"
                                name="roleCodes"
                                value={role.code}
                                defaultChecked={user.roles.includes(role.code)}
                                className="size-4 accent-[var(--color-primary)]"
                              />
                              {role.code}
                            </label>
                          ))}
                        </fieldset>
                        <div className="flex gap-2">
                          <button
                            type="submit"
                            disabled={pending}
                            className="flex h-8 items-center rounded-lg bg-primary px-3 text-xs font-medium text-primary-foreground transition-colors hover:bg-primary/90 disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                          >
                            {t.saveRoles}
                          </button>
                          <button
                            type="button"
                            onClick={() => setEditingRoles(null)}
                            className="flex h-8 items-center rounded-lg border border-border px-3 text-xs font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                          >
                            {t.cancelRoles}
                          </button>
                        </div>
                      </form>
                    )}
                  </td>
                  <td className="px-2 py-2.5 text-sidebar-foreground">
                    {user.isActive ? t.status.active : t.status.inactive}
                  </td>
                  {canManage && (
                    <td className="px-2 py-2.5 text-end">
                      <button
                        type="button"
                        disabled={pending}
                        onClick={() => run(() => setUserStatusAction(user.id, !user.isActive), user.email)}
                        className="flex h-8 items-center rounded-lg border border-border px-3 text-xs font-medium text-sidebar-foreground transition-colors hover:border-primary hover:bg-accent disabled:opacity-60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                      >
                        {user.isActive ? t.actions.deactivate : t.actions.reactivate}
                      </button>
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
    </div>
  );
}
