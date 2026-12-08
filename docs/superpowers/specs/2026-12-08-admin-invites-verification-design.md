# Admin Console + Invites + Email Verification — Design

Self-serve tenants can currently create a workspace and an admin, but cannot invite
teammates, and no email is ever verified. This wave closes the onboarding deferral:
a tenant admin console (extends the existing screens), email invites with token
acceptance, email verification with a badge, and editable tenant settings.

## Owner decisions (2026-12-08, this session)

1. **Delivery = dev-mode.** No SMTP, no new dependency: creating an invite or
   (re-)issuing a verification token returns the link in the API response exactly
   once; the admin/user copies and delivers it by any channel. A future SMTP wave
   can replace delivery without touching tokens.
2. **Console shape = extend existing screens + tenant settings.** No new /admin
   area: the Users screen gains an Invites section and per-user verification
   badges; the Account page gains a verification card and a Tenant settings card.
   Tenant settings editing adds a new Organization update endpoint.
3. **Invite model = token + public accept page.** Admin invites email + role(s);
   the system stores a pending invite with a single-use expiring token; the
   invitee opens a public `/invite/{token}` page and sets their own display name
   and password. Admin can revoke pending invites. Gated by the existing
   `iam.user.manage` (an invite is user management — no new invite perm codes).
4. **Verification = badge only, nothing gated.** Every user carries an
   email-verified timestamp; the Users list and Account page show it; nothing
   blocks on it. Every user can (re-)issue a verification link from the Account
   page. The signup admin starts unverified and receives a verification link in
   the signup response.

Approach: minimal columns + one invite table (approved over a generic token
table and an IEmailSender seam — YAGNI; dev-mode makes the seam dead code today).

## Ground facts (verified in code)

- `AppUser` has no verification column and no xmin concurrency token
  (IdentityConfigurations inline baseline). This wave adds verification columns
  but no user-field editing, so xmin stays out (add it when user-profile editing
  arrives).
- Email uniqueness is per-tenant: unique index `(TenantId, Email)` on `app_user`.
- `Tenant` (Organization): `Name`, `Code`, `DefaultLocale`, `RequireMakerChecker`;
  no update endpoint exists today. `Code` stays immutable (house rule: codes are
  identity).
- Public anonymous endpoints have a house pattern: no auth metadata, global
  rate-limit bucket covers them, `TenantResolutionMiddleware` passes them through
  (signup + login are the precedents; accept/verify join them).
- Public web pages have a house pattern: blank-layout screens outside the
  `(full)` shell (`/[lang]/signup` is the precedent; `/invite/[token]` and
  `/[lang]/verify` mirror it).
- Permission catalogue stands at 38 codes; this wave adds exactly one:
  `org.settings.manage` (38→39, granted to Admin only).
- Password policy: minimum 8 characters (same as signup/login).
- Tokens are stored as SHA-256 hashes; the raw token appears exactly once, in the
  API response that created it. Expired, used, revoked, or unknown tokens all
  answer the same 422 `TOKEN_INVALID` (no information leak).

## Data model (one migration)

- `app_user` += `email_verified_at_utc TIMESTAMP NULL`, `verification_token_hash
  TEXT NULL`, `verification_token_expires_utc TIMESTAMP NULL`. Issuing a token
  upserts both (one active token per user); verifying stamps the timestamp and
  clears the token columns.
- New table `iam.invite` (Identity module, inline configuration like `app_user` —
  no xmin): `id, tenant_id, email, role_codes JSONB, token_hash TEXT (unique),
  expires_at_utc, revoked_at_utc NULL, accepted_at_utc NULL, accepted_user_id
  NULL` + audit baseline (created_at/by, updated nullable). Composite FK
  `tenant_id → tenant.id`. Partial index `(tenant_id) WHERE accepted_at_utc IS
  NULL AND revoked_at_utc IS NULL` backing a service-level rule: one active
  invite per (tenant, email).

## API surface

| Route | Gate | Behavior |
|---|---|---|
| `POST /api/v1/iam/invites` | `iam.user.manage` | Body `{email, roleCodes[]}`. Validates email shape, roles exist in the tenant. 422 field errors: unknown role, invalid email; duplicate active invite → field error on `email`; email already a user in the tenant → 422 `EMAIL_TAKEN`. Success 201 + `{inviteId, email, expiresAtUtc, acceptUrl}` — `acceptUrl` contains the raw token and is returned only here. Invites expire 7 days after creation. Audit `iam.invite.created` + outbox `iam.invite.changed.v1`. |
| `GET /api/v1/iam/invites` | `iam.user.manage` | Pending (non-accepted, non-revoked, non-expired) invites: email, roleCodes, expiresAtUtc, createdAt. |
| `POST /api/v1/iam/invites/{id}/revoke` | `iam.user.manage` | Stamps `revoked_at_utc`. Already accepted/revoked → 422 `INVALID_STATE`. Audit `iam.invite.revoked` + outbox. |
| `POST /api/v1/iam/invites/accept` | **anonymous** | Body `{token, displayName, password}`. Token hash must match an invite that is not expired/used/revoked (else 422 `TOKEN_INVALID`). Validates display name + password (min 8). Re-checks the (tenant, email) uniqueness at accept time — if a user with that email appeared while the invite was pending → 422 `EMAIL_TAKEN` field error (the invite stays pending; admin revokes and re-invites). Creates the AppUser `Active` with the invite's roles (converted to `UserRole` rows), stamps the invite accepted. Issues NO session — the invitee proceeds to login. Audit `iam.invite.accepted` + outbox. 201 + `{userId, email}`. |
| `POST /api/v1/iam/verify` | **anonymous** | Body `{token}`. Hash matches a user's unexpired verification token (verification tokens expire 48 hours after issue) → stamps `email_verified_at_utc`, clears token columns. 200 `{verified: true}`. Else 422 `TOKEN_INVALID`. |
| `POST /api/v1/iam/verify/resend` | authenticated (self) | Re-issues the current user's verification token (invalidates any prior), returns `{verifyUrl}` once. 422 `ALREADY_VERIFIED` if already verified. |
| `PUT /api/v1/org/tenants/current` | `org.settings.manage` (new, Admin-only) | Body `{name, defaultLocale, requireMakerChecker}`. `name` required ≤80 chars, locale ∈ {en, bn}. Touch + audit `org.tenant.settings.updated` + outbox `org.tenant.settings.changed.v1`. 200 `TenantDto`. |

Signup response (`LoginResult`) gains `verifyUrl` (dev-mode, one-time) when the
fresh admin is unverified.

## Web surfaces

- **Users screen** (`/{lang}/users`, Admin): top Invites card — pending list
  (email, roles, expires, revoke button) + create form (email + role checkboxes);
  on success the accept URL renders once in a copyable field with the dev-mode
  note. Table: Verified/Unverified chip per user.
- **Account page** (`/{lang}/account`): Verification card (status + "Send
  verification link" → copyable link once; hides after verified); Tenant settings
  card (visible with `org.settings.manage`: name input, locale select, maker-
  checker toggle → PUT → refresh).
- **`/{lang}/invite/[token]`**: public blank-layout form (display name, password,
  confirm) → accept → success state linking to login. Invalid/expired token
  renders the invalid state.
- **`/{lang}/verify?token=…`**: public status page (verified ✓ / invalid or
  expired, with resend guidance pointing at the Account page).
- **SignupForm**: on success shows a copyable verification-link banner + "Continue
  to dashboard" (replaces the bare redirect for this flow).

All new copy lands in `lib/i18n/en.ts` + `bn.ts` in the same change (real Bangla,
compile-time parity). New public pages and the modified Users screen join the axe
sweep coverage (in-journey axe for the token pages — fixture-token routes).

## Testing

- **Unit:** invite validation matrix (duplicate active invite, unknown role, bad
  email, email-already-user), token hash round-trip, accept creates Active user
  with roles + stamps invite, expired/used/revoked → TOKEN_INVALID, verify stamps
  and clears, resend invalidates prior token, tenant settings validation (name
  required, locale ∈ {en,bn}).
- **Integration:** each endpoint happy + negative; anonymous reachability
  (Security suite, signup precedent); duplicate-email race on accept; matrix rows
  for the four gated routes; contract snapshot refreshed same-commit as routes.
- **Security:** accept/verify are anonymous-by-design probes (mirror
  SignupSecurityTests); token endpoints answer identically for unknown/expired/
  used tokens.
- **E2E:** invite journey (admin invites → fresh context accepts via the copied
  link → user visible with roles), verification journey (signup → copy link →
  verify → badge flips; resend from Account), tenant settings journey (toggle
  maker-checker → visible in audit viewer).
- **Smoke:** ~8 new probes (invite → accept → verified → tenant settings PUT).

## Explicitly deferred

SMTP/email delivery (dev-mode now — a future wave can add a real sender behind
the same token model); user email/profile editing (would need AppUser xmin);
billing/quota; custom domains; per-tenant locale negotiation (settings store the
locale; the negotiation wave consumes it).
