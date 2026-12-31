import type { Dict } from "./i18n/getDict";

/**
 * Field-error localization for the two forms whose API answers with English PROSE
 * instead of stable codes (IAM invites, org tenant settings). The web shows dict text
 * only — an API message is never rendered — so a bn user never meets an English
 * sentence under a Bangla label. The prose itself is deliberately not matched: it is
 * read from what the form SUBMITTED which rule fired, so a reworded API message cannot
 * silently swap one message for another.
 */

// Same shape as InviteService.EmailPattern — the invite endpoint's one email rule.
const EMAIL_PATTERN = /^[^@\s]+@[^@\s]+\.[^@\s]+$/;

/**
 * Localized messages for the invite form's fields. Precedence mirrors the service:
 * a malformed email is reported as such, otherwise EMAIL_TAKEN (a code that rides the
 * email field), otherwise the one rule left — a pending invite for that address.
 */
export function inviteFieldErrors(
  fieldErrors: Record<string, string[]> | undefined,
  t: Dict["users"],
  submitted: { email: string; roleCodes: string[] },
): Record<string, string[]> {
  const out: Record<string, string[]> = {};
  for (const [field, messages] of Object.entries(fieldErrors ?? {})) {
    if (field === "email") {
      // The checkboxes come from the tenant's role list, so this is the shape the API sees.
      const email = submitted.email.trim();
      out.email = [
        !EMAIL_PATTERN.test(email)
          ? t.invites.errors.emailInvalid
          : messages.includes("EMAIL_TAKEN")
            ? t.errors.emailTaken
            : t.invites.errors.emailPending,
      ];
    } else if (field === "roleCodes") {
      // Empty = nothing was picked; anything else = a role that no longer exists.
      out.roleCodes = [
        submitted.roleCodes.length === 0 ? t.invites.errors.roleCodesRequired : t.errors.roleInvalid,
      ];
    } else {
      out[field] = [t.errors.validationFailed];
    }
  }
  return out;
}

/** Localized messages for the workspace-settings form's fields. */
export function tenantSettingsFieldErrors(
  fieldErrors: Record<string, string[]> | undefined,
  t: Dict["account"]["tenantSettings"],
): Record<string, string[]> {
  const out: Record<string, string[]> = {};
  for (const field of Object.keys(fieldErrors ?? {})) {
    out[field] = [
      field === "name" ? t.errors.nameInvalid : field === "defaultLocale" ? t.errors.localeInvalid : t.errors.validationFailed,
    ];
  }
  return out;
}
