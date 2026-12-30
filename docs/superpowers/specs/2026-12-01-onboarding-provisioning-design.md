# Onboarding UI + Provisioning API — Design

Date: 2026-12-01 · Status: approved by owner (approach A, thin vertical slice) · implemented by `docs/superpowers/plans/2026-12-01-onboarding-provisioning.md` (landed 2026-12-07)

## Purpose

Self-serve workspace signup for the RMG pilot: anyone can create a tenant and become
its admin in one step; login disambiguates cross-tenant emails. Minimal vertical
slice per owner ruling — admin tenant console, invites, and email verification are
explicitly deferred.

## Owner decisions (2026-12-01)

1. Self-serve signup — public (unauthenticated) provisioning endpoint, rate-limited + validated.
2. One-step first admin — the signup form creates tenant + admin and signs in.
3. Email lookup + picker at login — no subdomains, no extra login field.
4. Minimal vertical slice (YAGNI).
5. Approach A: thin vertical slice mirroring the house pattern (approved over
   Seeder-runtime-reuse and outbox-async provisioning).

## Ground facts (verified in code)

- Email uniqueness is per-tenant: unique index `(TenantId, Email)` on AppUser — the
  same email may exist in several tenants, so login needs disambiguation.
- `Tenant` (Organization module): `Name`, `Code`, `DefaultLocale`, `RequireMakerChecker`.
- `Role` (Identity module) is tenant-scoped (`TenantId`, `Code`); grant sets live as
  arrays in `src/Database/Seeder.cs` (`MerchandiserPerms` / `ApproverPerms`, admin
  gets the full catalogue).
- Sessions are httpOnly `rmg_session` JWTs minted by `src/BuildingBlocks/Auth/JwtIssuer.cs`
  carrying `sub` / `tid` / `fid` / `perm` claims; `TenantResolutionMiddleware` reads `tid`.
- Password hashing: `PasswordHasher<AppUser>` (Seeder.cs:164 pattern).
- OrgController already owns `[Route("api/v1/org")]` (facilities endpoints).
- Web login proxies through `apps/web/src/app/api/auth/login` (route handler).

## Backend

- `POST /api/v1/org/tenants/signup` in OrgController — public, no permission check;
  the existing global rate-limit bucket applies. No Idempotency-Key requirement:
  unique constraints bound retries (a replay lands as 422 field errors, not corruption).
- Request: `{ tenantName (1–80 chars), adminEmail (email format), password (min 8 chars) }`.
- Response: `Envelope<SignupResult { tenantId, tenantName }>` + the session cookie set
  by the same minting path as login (`sub` = admin user id, `tid` = new tenant id,
  `fid` = null, `perm` = full catalogue claims) — the signer-in is the admin, immediately.
- New `ProvisioningService` (Organization module, Application layer) does the whole
  provisioning in ONE `SaveChanges` transaction:
  - `Tenant { Name = tenantName; Code = slug(tenantName) made globally unique with
    "-2"/"-3"… suffixes on collision; DefaultLocale = "en"; RequireMakerChecker = false
    (demo-consistent) }`.
  - Per-tenant `Role` rows from the SHARED role catalogue — extraction: the grant-set
    arrays move from `Seeder.cs` into one shared source (Identity module Application),
    consumed by both Seeder and ProvisioningService; roles seeded: Admin (full
    catalogue), Merchandiser, Approver — same three as the demo.
  - Admin `AppUser` (email, `PasswordHasher<AppUser>` hash) + `UserRole` admin↔Admin.
- Login disambiguation (the API login endpoint — file pinned at plan time): look up
  AppUser by email across ALL tenants:
  - 0 users → invalid credentials (unchanged).
  - 1 user → mint token (unchanged behavior; existing clients unaffected).
  - >1 users → `200 { status: "ambiguous", tenantOptions: [{ tenantId, tenantName }] }`,
    no token; the client re-POSTs `{ email, password, tenantId }` and the endpoint
    validates that specific user, then mints.
  - Wrong password with a chosen tenantId → invalid credentials (no tenant existence
    leak beyond the names the ambiguity step already returned).
- Error mapping: empty/too-long name, malformed email, short password →
  `VALIDATION_FAILED` field errors; everything else follows the house Envelope codes.

## Frontend

- `/[lang]/signup` page, outside the `(full)` shell like `/login`: workspace name,
  email, password, confirm-password (client-side match + required). Server action
  `signUp(lang, prevState, formData)` in the house action-state pattern; a new web
  proxy route `apps/web/src/app/api/auth/signup` mirrors the login proxy so the API's
  session cookie lands; success → `redirect("/{lang}/dashboard")`.
- Login page: an `ambiguous` response opens the tenant picker (house overlay
  discipline: dialogKeys claim/release, Escape unwinds); choosing a tenant re-submits
  with `tenantId`.
- Dicts: every new key in `en.ts` AND `bn.ts` in the same commit; bn strings real
  Bangla; codes Latin with `dir="auto"`.
- No new dependencies. Fresh admin lands on the standard dashboard; empty modules
  show the existing empty states.

## Testing

- Unit: ProvisioningService — atomic tenant+roles+admin creation, slug collision
  suffixing, password hash round-trip.
- Integration: signup happy path (tenant + 3 roles + admin with full catalogue);
  malformed payloads → 400 field errors; second signup reusing the same email in its
  own new tenant succeeds (cross-tenant rule); login: single-tenant email → token,
  cross-tenant email → `tenantOptions`, `tenantId` re-POST → token, wrong password →
  invalid credentials.
- Security: the unauthenticated endpoint is reachable without a session (expected),
  negative probes 4xx, rate-limit bucket engaged.
- E2E: signup journey (form → dashboard as the new admin) and the login picker
  journey (sign up with a timestamped email, sign out, sign in with the same email →
  picker appears → choose → dashboard) — rerun-safe against the accumulating dev DB.
- Smoke: a signup probe line in `scripts/smoke.sh` (scratch tenant + ambiguous login probe).

## Explicitly deferred

Admin tenant console; email invites/verification; billing/quota; custom domains;
per-tenant locale negotiation (`DefaultLocale = "en"` until that wave).

## Plan-time pins

- Login endpoint pinned: the minimal-API login in `src/Api/Program.cs` (the plan edits it in place).
- Password policy final numbers (min 8; align with the demo `Seed__AdminPassword` style).
- Shared role-catalogue home (Identity Application) — extraction shape.
