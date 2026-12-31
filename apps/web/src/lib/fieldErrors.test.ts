import { describe, expect, it } from "vitest";
import { inviteFieldErrors, tenantSettingsFieldErrors } from "./fieldErrors";
import { bn } from "./i18n/bn";
import { en } from "./i18n/en";
import type { Dict } from "./i18n/getDict";

/** Every string a dictionary can show — the only text the UI may render. */
function dictStrings(value: unknown, seen = new Set<unknown>()): Set<string> {
  if (typeof value === "string") return new Set([value]);
  const out = new Set<string>();
  if (value && typeof value === "object" && !seen.has(value)) {
    seen.add(value);
    for (const inner of Object.values(value as Record<string, unknown>))
      for (const s of dictStrings(inner, seen)) out.add(s);
  }
  return out;
}

const locales = { en, bn } as Record<"en" | "bn", Dict>;

describe("inviteFieldErrors", () => {
  // The invite endpoint answers with English prose (InviteService.CreateInviteAsync).
  const invitee = { email: "someone@acme.test", roleCodes: ["Merchandiser"] };

  it("a well-formed email the API refused on the email field already has a pending invite", () => {
    const t = en.users;
    expect(
      inviteFieldErrors({ email: ["This email already has a pending invite."] }, t, invitee),
    ).toEqual({ email: [t.invites.errors.emailPending] });
  });

  it("a malformed email is an invalid address", () => {
    const t = en.users;
    expect(
      inviteFieldErrors({ email: ["Enter a valid email address."] }, t, { ...invitee, email: "not-an-email" }),
    ).toEqual({ email: [t.invites.errors.emailInvalid] });
  });

  it("EMAIL_TAKEN rides the email field as a code", () => {
    const t = en.users;
    expect(inviteFieldErrors({ email: ["EMAIL_TAKEN"] }, t, invitee)).toEqual({ email: [t.errors.emailTaken] });
  });

  it("an empty role selection is a missing pick; a non-empty one names a role that no longer exists", () => {
    const t = en.users;
    expect(inviteFieldErrors({ roleCodes: ["Select at least one role."] }, t, { ...invitee, roleCodes: [] })).toEqual({
      roleCodes: [t.invites.errors.roleCodesRequired],
    });
    expect(inviteFieldErrors({ roleCodes: ["Ghost"] }, t, { ...invitee, roleCodes: ["Ghost"] })).toEqual({
      roleCodes: [t.errors.roleInvalid],
    });
  });

  it("is not moved by the API's wording — only by what was submitted", () => {
    const t = en.users;
    const reworded = { email: ["Reworded by a later API."], roleCodes: ["Also reworded."] };
    expect(inviteFieldErrors(reworded, t, invitee)).toEqual({
      email: [t.invites.errors.emailPending],
      roleCodes: [t.errors.roleInvalid],
    });
    expect(inviteFieldErrors(reworded, t, { email: "nope", roleCodes: [] })).toEqual({
      email: [t.invites.errors.emailInvalid],
      roleCodes: [t.invites.errors.roleCodesRequired],
    });
  });

  it("never passes an API string through — in either locale, mapped or not", () => {
    const allowed: Record<"en" | "bn", Set<string>> = { en: dictStrings(en), bn: dictStrings(bn) };
    const inputs: Record<string, string[]>[] = [
      { email: ["Enter a valid email address."], roleCodes: ["Select at least one role."] },
      { email: ["Some prose nobody mapped."], roleCodes: ["Ghost"], mystery: ["?"] },
      { email: ["Enter a valid email address.", "EMAIL_TAKEN"], roleCodes: ["A", "B"] },
    ];
    for (const lang of ["en", "bn"] as const) {
      for (const input of inputs) {
        const shown = dictStrings(inviteFieldErrors(input, locales[lang].users, { email: "nope", roleCodes: [] }));
        expect(shown.size).toBeGreaterThan(0);
        for (const s of shown) expect(allowed[lang].has(s), `${lang}: "${s}"`).toBe(true);
      }
      // Each field keeps its own slot with exactly one message.
      expect(inviteFieldErrors(inputs[1], locales[lang].users, invitee)).toEqual({
        email: [locales[lang].users.invites.errors.emailPending],
        roleCodes: [locales[lang].users.errors.roleInvalid],
        mystery: [locales[lang].users.errors.validationFailed],
      });
    }
  });

  it("answers an empty object when the API sent no field errors", () => {
    expect(inviteFieldErrors(undefined, en.users, invitee)).toEqual({});
    expect(inviteFieldErrors({}, en.users, invitee)).toEqual({});
  });
});

describe("tenantSettingsFieldErrors", () => {
  // The settings endpoint's prose (TenantService.UpdateSettingsAsync).
  const nameError = { name: ["Name must be 1–80 characters."] };

  it("maps the name and locale fields to dict text", () => {
    const t = en.account.tenantSettings;
    expect(tenantSettingsFieldErrors(nameError, t)).toEqual({ name: [t.errors.nameInvalid] });
    expect(tenantSettingsFieldErrors({ defaultLocale: ["Locale must be 'en' or 'bn'."] }, t)).toEqual({
      defaultLocale: [t.errors.localeInvalid],
    });
  });

  it("is not moved by the API's wording", () => {
    const t = en.account.tenantSettings;
    expect(tenantSettingsFieldErrors({ name: ["Reworded by a later API."] }, t)).toEqual({ name: [t.errors.nameInvalid] });
  });

  it("never passes an API string through — in either locale, mapped or not", () => {
    const allowed: Record<"en" | "bn", Set<string>> = { en: dictStrings(en), bn: dictStrings(bn) };
    const inputs: Record<string, string[]>[] = [
      nameError,
      { name: ["Reworded by a later API."], defaultLocale: ["fr"], mystery: ["?"] },
    ];
    for (const lang of ["en", "bn"] as const) {
      for (const input of inputs) {
        const shown = dictStrings(tenantSettingsFieldErrors(input, locales[lang].account.tenantSettings));
        expect(shown.size).toBeGreaterThan(0);
        for (const s of shown) expect(allowed[lang].has(s), `${lang}: "${s}"`).toBe(true);
      }
    }
  });

  it("answers an empty object when the API sent no field errors", () => {
    expect(tenantSettingsFieldErrors(undefined, en.account.tenantSettings)).toEqual({});
  });
});
