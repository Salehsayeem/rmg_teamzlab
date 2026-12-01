# Onboarding UI + Provisioning API Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Self-serve workspace signup (tenant + admin provisioned in one step, auto signed-in) and cross-tenant email disambiguation at login (picker when the email exists in several tenants).

**Architecture:** One public signup endpoint in OrgController delegating to a new Organization-module ProvisioningService (store-seam pattern like `IAuthUserStore`); the shared permission/role catalogue moves from Seeder into Identity.Application so Seeder and provisioning share one source. Login gains an ambiguity branch in `LoginService` (password verified across candidates BEFORE options are returned). Web mirrors the login stack: a signup proxy route + signup form page, and a tenant picker in LoginForm.

**Tech Stack:** .NET minimal-API + controllers (Envelope/RmgProblem), xUnit (Unit/Integration/Security/Contract), Next.js 16 / TS / Tailwind v4, Playwright, `scripts/smoke.sh`. No new dependencies.

**Spec:** `docs/superpowers/specs/2026-12-01-onboarding-provisioning-design.md` — the plan argues from it; executors read both.

## Global Constraints

- No new npm or NuGet dependencies (standing ruling).
- Conventional Commits + `Co-Authored-By: Claude Fable 5.2 <noreply@anthropic.com>`; commit + push each gate-green task/wave to `origin main` without asking (house standing order; work happens on main, no worktree — house precedent).
- Every dict key lands in `lib/i18n/en.ts` AND `lib/i18n/bn.ts` in the same commit; bn strings real Bangla; business codes Latin with `dir="auto"`.
- Errors are `RmgProblem` codes only (`VALIDATION_FAILED` with field errors via `ValidationFailedProblem`, `RmgProblem.cs:19`); responses are `Envelope<T>.Of(...)`; no ad-hoc error shapes.
- Gate per task where tests exist: `dotnet test` for the touched suite + full suite at the wave gate; web: `npm run build` + `npm run lint` + `npm test`. Machine lessons: stop dev servers before rebuilds (bin DLL locks); run heavy gates foreground sequential (ports 5101/3101); Contract suite may need its OpenAPI snapshot refreshed when request/response shapes change — refresh it in the same commit as the change.
- The signup endpoint is anonymous ON PURPOSE: `TenantResolutionMiddleware` passes unauthenticated requests through (its own header comment), and `/api/v1/auth/login` already runs bare — mirror that (no auth metadata, no endpoint rate-limit policy; the global bucket covers it).

## Review Focus

1. **Cross-tenant duplicate email, both active:** login must NEVER silently pick a first match (the current `FindActiveByEmailAsync` is `FirstOrDefaultAsync` — this plan replaces that behavior). Pinned: Integration Task 4 (ambiguous response lists both tenants) + E2E Task 7 (picker journey).
2. **Wrong password with a cross-tenant email:** must return `INVALID_CREDENTIALS` with NO `tenantOptions` — tenant names leak only after the password verifies against at least one candidate. Pinned: Integration Task 4.
3. **Bangla (non-Latin) workspace name:** slugification falls back to `"workspace"` + uniqueness suffix; signup succeeds with a Bangla name. Pinned: Unit Task 2.
4. **Signup session actually lands in the browser:** the token must survive the web proxy into the httpOnly cookie — a broken proxy shows as the E2E signup journey bouncing back to /login. Pinned: E2E Task 7.
5. **Ambiguous login is a 200 envelope, not an error:** the login page renders the picker from data, never through an error path. Pinned: Integration Task 4 + proxy pass-through Task 6.

---

### Task 1: Shared permission + role catalogue extraction (Identity.Application)

**Files:**
- Create: `src/Modules/Identity/Application/PermissionCatalogue.cs` (namespace `Rmg.Modules.Identity.Application`)
- Modify: `src/Database/Seeder.cs` (delete its local catalogue + grant arrays; consume the new catalogue)

**Interfaces:**
- Produces: `PermissionCatalogue.Entries : IReadOnlyList<(string Code, string Description)>` — the full permission catalogue moved verbatim from Seeder; `PermissionCatalogue.AllCodes : IReadOnlyList<string>`; `PermissionCatalogue.Roles : IReadOnlyList<(string Code, string[] Permissions)>` = `[("Admin", AllCodes), ("Merchandiser", MerchandiserPerms), ("Approver", ApproverPerms)]` (arrays moved verbatim from Seeder.cs:67–91).
- Consumes: nothing new (pure static data).

- [ ] **Step 1:** Move `Permissions` catalogue array and `MerchandiserPerms`/`ApproverPerms` from `Seeder.cs` into `PermissionCatalogue` (verbatim values); build the three role entries (`Admin` = `AllCodes`).
- [ ] **Step 2:** Rewire `Seeder.cs`: permission ensure uses `PermissionCatalogue.Entries`, role/grant loops use `PermissionCatalogue.Roles` (values unchanged — this is a pure refactor).
- [ ] **Step 3:** Run the seed-related suites to prove behavior preserved.

Run: `dotnet test tests/Unit --filter Category!=Load` then `dotnet test tests/Integration --filter "FullyQualifiedName~SeedGrants"`
Expected: all green, same counts as before the refactor (record the numbers in the commit message body).

- [ ] **Step 4:** Commit `refactor(identity): shared permission + role catalogue for seeding and provisioning`.

### Task 2: ProvisioningService + store seam + unit tests

**Files:**
- Create: `src/Modules/Organization/Application/OrganizationProvisioning.cs` — seam `IOrganizationProvisioningStore`, result records, and `ProvisioningService` (one focused file, house style: LoginService lives in one file).
- Create: `src/Modules/Organization.Application.Tests/` or the existing Organization unit-test location — mirror where other module unit tests live (check `tests/Unit` layout first).
- Modify: none else.

**Interfaces:**
- Produces:
  - `interface IOrganizationProvisioningStore { Task<bool> TenantSlugExistsAsync(string slug, CancellationToken ct); Task AddProvisionedTenantAsync(Tenant tenant, IReadOnlyList<Role> roles, IReadOnlyList<RolePermission> grants, AppUser admin, UserRole adminLink, CancellationToken ct); }`
  - `record SignupRequest(string TenantName, string Email, string Password)`
  - `sealed class ProvisioningService(IOrganizationProvisioningStore store)` with `Task<ProvisionedAccount> ProvisionAsync(SignupRequest request, CancellationToken ct = default)`
  - `record ProvisionedAccount(Tenant Tenant, AppUser Admin, IReadOnlyList<string> AllPermissionCodes, IReadOnlyList<string> AdminRoleCodes)` — AdminRoleCodes = `["Admin"]`; AllPermissionCodes = `PermissionCatalogue.AllCodes` (for minting).
- Consumes: Task 1's `PermissionCatalogue`; `PasswordHasher<AppUser>` (Microsoft.AspNetCore.Identity, as Seeder.cs:164).

Behavior pinned by the spec:
- Validation (in this order, single `ValidationFailedProblem` with all field errors): `tenantName` empty or > 80 chars → `tenantName`; email not matching a basic `@"^[^@\s]+@[^@\s]+\.[^@\s]+$"` → `email`; password length < 8 → `password`.
- Slug: lowercase; every non `a–z0–9` run → `-`; trim `-`; empty result (e.g. a Bangla-only name) → `"workspace"`; on `TenantSlugExistsAsync` → append `-2`, `-3`, … until free.
- Atomicity: exactly one call to `AddProvisionedTenantAsync` carrying all five pieces (tenant, 3 roles from `PermissionCatalogue.Roles` mapped to the tenant id, one `RolePermission` row per role entry, admin `AppUser` with `PasswordHasher.HashPassword`, one `UserRole` linking admin↔Admin role).
- `AppUser`: `IsActive = true`, `DisplayName` = the part of the email before `@`, `Revision = 1`, `CreatedAtUtc = DateTime.UtcNow`, `CreatedBy = "signup"`.

- [ ] **Step 1: Write the failing unit tests** (xUnit): slugify latin (`"Acme Corp"` → `acme-corp`), Bangla-only (`"ব্লু মল"` → `workspace`), collision suffix (store says `acme-corp` exists → `acme-corp-2`), validation collects all three field errors at once, happy path issues exactly one `AddProvisionedTenantAsync` with 3 roles and a hashed password (`PasswordHasher.VerifyHashedPassword` round-trip).
- [ ] **Step 2:** Run them.
Run: `dotnet test tests/Unit --filter "FullyQualifiedName~Provisioning"`
Expected: FAIL (types missing).
- [ ] **Step 3:** Implement `ProvisioningService` + records + seam.
- [ ] **Step 4:** Run again.
Run: same command. Expected: PASS.
- [ ] **Step 5:** Commit `feat(organization): provisioning service — tenant + roles + admin in one store call`.

### Task 3: Database store impl + signup endpoint + integration/security tests

**Files:**
- Create: `src/Database/OrganizationProvisioningStore.cs` (implements the seam; mirror `src/Database/AuthUserStore.cs` style)
- Modify: `src/Api/Controllers/OrgController.cs` (+`[HttpPost("tenants/signup")]`), `src/Api/Program.cs` (+DI registration)
- Test: `tests/Integration/Modules/Organization/ProvisioningEndpointTests.cs`, `tests/Security/` (mirror an existing probe file's shape)

**Interfaces:**
- Consumes: Task 2's seam + service; `IJwtIssuer.IssueAsync(user, perms, roles, tenantName)` (same call shape `LoginService` uses); `Envelope<LoginResult>.Of(...)`; `LoginResult`/`LoginUserSummary` from `Rmg.BuildingBlocks.Auth`.
- Produces: `POST /api/v1/org/tenants/signup` → `200 Envelope<LoginResult>` (accessToken + expiresInSeconds + user summary); `400` `VALIDATION_FAILED` with `errors` field map on bad payloads. Anonymous (no auth metadata; global rate-limit bucket only).

- [ ] **Step 1: Write the failing integration tests** — happy signup (200; envelope has non-empty accessToken; DB contains the tenant + 3 roles + admin user whose email matches; admin's permission set = full catalogue via the roles), same `tenantName` twice → two tenants with distinct codes, password 7 chars → 400 with `errors` containing `password`.
- [ ] **Step 2:** Run.
Run: `dotnet test tests/Integration --filter "FullyQualifiedName~ProvisioningEndpoint"`
Expected: FAIL (route missing → 404).
- [ ] **Step 3:** Implement store + endpoint + DI.
- [ ] **Step 4:** Run again. Expected: PASS.
- [ ] **Step 5: Security tests** — unauthenticated POST reaches the endpoint (asserts NOT 401 — anonymous by design; pin with a comment citing TenantResolutionMiddleware pass-through); empty body → 4xx. Run `dotnet test tests/Security`. Expected: PASS.
- [ ] **Step 6:** Commit `feat(org): public tenant signup endpoint — provisioning + session token`.

### Task 4: Login disambiguation (service + store + endpoint) + contract refresh

**Files:**
- Modify: `src/BuildingBlocks/Auth/LoginService.cs` (records + branching), `src/BuildingBlocks/Auth/AuthEndpointsMap.cs` (return union), `src/Database/AuthUserStore.cs` (+multi-user lookup + tenant-names lookup)
- Test: the existing auth integration tests (locate via `grep -rln "auth/login\|LoginService" tests/Integration tests/Contract`), Contract suite snapshot

**Interfaces:**
- Produces:
  - `record LoginRequest(string Email, string Password, Guid? TenantId = null)`
  - `record LoginTenantOption(Guid TenantId, string TenantName)`
  - `record LoginAmbiguity(string Status, IReadOnlyList<LoginTenantOption> TenantOptions)` — `Status` is always `"ambiguous"`
  - `IAuthUserStore` +`Task<IReadOnlyList<AppUser>> FindAllActiveByEmailAsync(string email, CancellationToken ct)` and +`Task<IReadOnlyList<(Guid Id, string Name)>> GetTenantNamesAsync(IReadOnlyList<Guid> tenantIds, CancellationToken ct)`
- Wire: ambiguous → `200 Envelope<LoginAmbiguity>`; success unchanged `Envelope<LoginResult>`. Both from the same endpoint.
- Disambiguation semantics (spec-pinned): fetch all active users for the email; 0 → `INVALID_CREDENTIALS`; verify the password against every candidate with `PasswordHasher.VerifyHashedPassword`; none verifies → `INVALID_CREDENTIALS` (no tenant names leaked); some verify → if `TenantId` supplied, pick the verifying user with that tenant (none → `INVALID_CREDENTIALS`) else if exactly one verifying candidate → sign in, else `LoginAmbiguity` listing ONLY the verifying candidates' tenants.

- [ ] **Step 1: Write the failing integration tests** — (a) two active users with one email (seed two tenants in the test fixture) + correct password → `200` with `status: "ambiguous"` and both tenant options, no `accessToken`; (b) same but wrong password → 401 `INVALID_CREDENTIALS`, body has no `tenantOptions`; (c) ambiguous email + `tenantId` + correct password → `Envelope<LoginResult>` whose token decodes to that tenant; (d) single-tenant email (existing demo users) → token, unchanged.
- [ ] **Step 2:** Run. Expected: FAIL (multi-user path returns first match / no ambiguity branch).
- [ ] **Step 3:** Implement records, store methods, service branching, endpoint union.
- [ ] **Step 4:** Run again. Expected: PASS.
- [ ] **Step 5:** Contract suite — the login contract changed (optional `tenantId`, union response). Run `dotnet test tests/Contract`; refresh the OpenAPI snapshot with the suite's accepted refresh mechanism if it fails on the diff, in the same commit.
- [ ] **Step 6:** Full backend suite.
Run: `dotnet test tests/Unit && dotnet test tests/Integration && dotnet test tests/Security && dotnet test tests/Contract`
Expected: all green.
- [ ] **Step 7:** Commit `feat(auth): cross-tenant login disambiguation — verified-candidates tenant picker`.

### Task 5: Web signup proxy + signup form + page + dicts

**Files:**
- Create: `apps/web/src/app/api/auth/signup/route.ts` (mirror `apps/web/src/app/api/auth/login/route.ts`: forwards to `${API_URL}/org/tenants/signup`, upgrades `accessToken` into the httpOnly `rmg_session` cookie)
- Create: `apps/web/src/components/auth/SignupForm.tsx` (client; mirror `LoginForm.tsx` structure and error-banner discipline)
- Create: `apps/web/src/app/[lang]/signup/page.tsx` (mirror `[lang]/login/page.tsx` placement — outside the `(full)` shell; link back to login)
- Modify: `apps/web/src/lib/i18n/en.ts` + `bn.ts` (+`signup.*`: title, subtitle, workspace label/placeholder, email, password, confirm, submit/submitting, haveAccount link, errors.required/passwordMismatch/generic/network; +`login.tenantPicker.*`: title, submit label)

**Interfaces:**
- Consumes: Task 3's endpoint wire shape (`Envelope<LoginResult>`; `VALIDATION_FAILED` problems with field keys `tenantName|email|password`).
- Produces: `/[lang]/signup` reachable signed-out; on success the session cookie is set and the user lands on `/{lang}/dashboard`.

- [ ] **Step 1:** Implement proxy + form + page + dicts (bn real Bangla; confirm-password client match; field errors under inputs keyed by the API's field names; banner on other codes; no vitest — no pure helper, house precedent).
- [ ] **Step 2:** `npm run build` + `npm run lint` in apps/web. Expected: green (dict parity type-checked by `Dict`).
- [ ] **Step 3:** Route check: boot API 5101 + web 3101, sign out state, `/en/signup` + `/bn/signup` render (curl 200 + marker string), submit creates a real tenant (distinct timestamped email) and lands on the dashboard; screenshots ×4. Stop servers.
- [ ] **Step 4:** Commit `feat(web): workspace signup page + proxy`.

### Task 6: Login tenant picker

**Files:**
- Modify: `apps/web/src/app/api/auth/login/route.ts` (forward the ambiguity envelope to the client as data — no error translation)
- Modify: `apps/web/src/components/auth/LoginForm.tsx` (ambiguous → picker state: radio list of `tenantOptions`, continue re-POSTs with `tenantId`; Escape unwinds the picker back to the form — `dialogKeys` discipline; wrong-password re-post failure → normal error banner)

**Interfaces:**
- Consumes: Task 4's wire (`Envelope<LoginAmbiguity>` on the same endpoint; `Envelope<LoginResult>` when `tenantId` supplied).
- Produces: signed-in dashboard for the chosen tenant.

- [ ] **Step 1:** Implement proxy pass-through + picker (bn labels already added in Task 5).
- [ ] **Step 2:** `npm run build` + `npm run lint`. Expected: green.
- [ ] **Step 3:** Manual route check: with a cross-tenant email (created in Task 7's fixtures — defer full check to Task 7 if no duplicate exists yet), picker renders and re-login works.
- [ ] **Step 4:** Commit `feat(web): login tenant picker for cross-tenant emails`.

### Task 7: E2E journeys + a11y + smoke + wave gate + roadmap

**Files:**
- Modify: `tests/E2E/screens.spec.ts` (+signup journey, +picker journey), `tests/E2E/wave1-a11y.spec.ts` (+`/en/signup`, `/bn/signup`), `scripts/smoke.sh` (+signup probe, +ambiguous login probe), `docs/ROADMAP.md` (one-liner)

**Interfaces:**
- Consumes: Tasks 3–6 surfaces end-to-end.

- [ ] **Step 1: E2E signup journey** — fresh context (no storage state), `/en/signup` → fill timestamped workspace/email → submit → lands on `/en/dashboard` (proves the cookie); header identity shows the admin display name.
- [ ] **Step 2: E2E picker journey** — in the SAME test after the signup, open a second context without storage, `/en/login` with the same timestamped email → picker appears listing the new tenant (plus any earlier fixture tenant with the same email — use the timestamped email so exactly one exists, then create the second signup in the test itself for a genuine two-option picker) → choose the first → dashboard.
- [ ] **Step 3:** a11y PAGES additions; run `npx playwright test` (full suite from tests/E2E). Expected: all green (previous 104 + new).
- [ ] **Step 4:** smoke probe lines (scratch DB: signup → 200 token; second signup same email → 200; login → ambiguous; login + tenantId → token). Run `bash scripts/smoke.sh`. Expected: all pass, updated count in output.
- [ ] **Step 5:** Full wave gate foreground sequential: `npm run build`, `npm run lint`, `npm test` (vitest), `npx playwright test`, `bash scripts/smoke.sh`, and the four dotnet suites. Expected: all green.
- [ ] **Step 6:** ROADMAP one-liner (onboarding slice landed; deferred list updated: admin console/invites/verification remain). Commit `feat(onboarding): self-serve signup + cross-tenant login picker — pilot onboarding slice` and push.
