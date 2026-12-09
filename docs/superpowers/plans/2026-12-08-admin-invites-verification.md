# Admin Console + Invites + Email Verification Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Close the onboarding deferral — tenant admins invite teammates via single-use expiring tokens with a public accept page, every user carries an email-verification badge with self-service re-issue, and tenant settings (name/locale/maker-checker) become editable.

**Architecture:** Identity module gains `InviteService` behind an `IInviteRepository` seam (house discipline: stage → audit+outbox → one SaveChanges) over a new `iam.invite` table; `app_user` gains verification columns. Organization module gains tenant-settings update. Two anonymous endpoints join signup's pattern; four gated routes join the permission matrix. Web: the Users and Account screens extend, two public blank-layout pages mirror signup, and the signup/invite flows surface one-time dev-mode links.

**Tech Stack:** .NET controllers + xUnit (Unit/Integration/Security/Contract), EF migration, OpenAPI snapshot, Next.js 16 / React 19, vitest, Playwright E2E, `scripts/smoke.sh`. No new npm or NuGet dependencies.

**Spec:** `docs/superpowers/specs/2026-12-08-admin-invites-verification-design.md` — the plan argues from it; executors read both.

## Global Constraints

- No new npm or NuGet dependencies; tokens stored ONLY as SHA-256 hashes; raw tokens appear exactly once (in the creating response).
- Conventional Commits + `Co-Authored-By: Claude Fable 5.2 <noreply@anthropic.com>`; commit + push each gate-green task to `origin main` without asking (house standing order). Execution via **Opus 5.5 subagents** (implementer + reviewer per task, subagent-driven-development) per owner direction; controller coordinates and runs the final gate.
- Dict keys land in `apps/web/src/lib/i18n/en.ts` AND `bn.ts` in the same commit; bn real Bangla.
- Errors are `RmgProblem` codes only; success is `Envelope<T>.Of`; uniform `TOKEN_INVALID` for unknown/expired/used/revoked tokens (no oracle); anonymous endpoints carry no auth metadata and ride the global rate-limit bucket (signup precedent).
- **Catalogue growth rule (last wave's lesson):** this wave grows the catalogue 38→39 (`org.settings.manage`). The SAME commit MUST grep-and-update every count pin — `HarnessTests.cs` (permission + Admin role_permission 37→38→39 literals), `SeedGrantsTests.cs` (Admin count + array), `ProvisioningEndpointTests.cs` (perms count) — filtered gates cannot see them.
- Machine lessons: explicit `cd` per gate segment (chains drift); never trust `cmd | tail` exit codes — read counts; stop dev servers before rebuilds; E2E (3101/5101) and smoke share `rmg_t23_scratch` — sequential only.
- Gate cadence: per task the touched suites + targeted E2E; FULL gate at Task 8.

## Review Focus

1. **Token integrity:** raw tokens never persisted or logged; comparisons hash-only; accept/verify answer uniform `TOKEN_INVALID` for unknown/expired/used/revoked (no validity oracle). Pinned: Task 2 integration tests + Task 7 E2E invalid-token probe.
2. **Accept atomicity under collision:** concurrent accepts and email-appears-mid-pending — single-use enforced by the accepted stamp + one SaveChanges; the (tenant, email) re-check answers `EMAIL_TAKEN` with the invite left pending. Pinned: Task 2 race test.
3. **Public abuse surface:** accept/verify carry no auth metadata but sit under the global rate bucket; password policy min 8; the invite LIST requires `iam.user.manage` (validity probing impossible for anonymous callers). Pinned: Task 2 Security probes.
4. **Role integrity at accept:** invite roles are validated at create AND re-resolved at accept — a role deleted mid-flight fails the accept cleanly (422 field error), never a partial user. Pinned: Task 1 unit + Task 2 integration.
5. **Badge honesty:** `email_verified_at_utc` is set ONLY by token confirmation — signup admins and accepted invitees start UNVERIFIED (the accept response carries a one-time `verifyUrl`, dev-mode). Pinned: Task 1 unit + Task 7 E2E badge journey.

## Skills & references (owner-supplied 2026-12-09)

The owner's standing skill list. All names below verified invokable on this machine on the date given; executors invoke them by exact name via the Skill tool at each matching task's review step (a fresh subagent sees only this plan — exact names are the contract). `claudemem` is installed but disabled until the owner enables it via `/plugin`.

| Invoke as | Owner aliases | Covers | Wave application |
|---|---|---|---|
| `impeccable` | `/impeccable` | UI design/critique/polish/motion review | Tasks 4–6 screens + components, before each task commit |
| `web-design-guidelines` | `/webdesignguideline` (tolerates the `/web desgin guideline` typo) | Web Interface Guidelines audit | Tasks 4–6 UI code |
| `design-taste-frontend` | `/tasteskills`, `/tasteskill` | anti-slop frontend taste | Tasks 4–6, esp. the public invite/verify pages |
| `uiuxpromax` | `/uiuxpromax` | `ui-ux-pro-max` family: palettes, type pairing, UX/a11y | Tasks 4–6 polish decisions |
| `awesomedesign` | `/awesomedesign` | umbrella alias chaining the four UI skills above | one-stop UI sweep alternative |
| `unslop` | `/unslop` | AI-writing-pattern audit | dict strings + docs prose (en; bn parity follows en meaning, not prose-styling) |
| `humanizer:humanizer` | `/humanizer` | humanize prose | same surfaces as unslop |
| `hallmark:hallmark` | `/hallmark` | author-voice prose check | same surfaces as unslop |
| `ponytail:ponytail` | `/ponytail` | smallest-complete-change discipline | standing — already active, level full |
| `find-skills` | `/findskills` | discover/install skills on a new need | on-demand |
| `anthropicskills` | `/anthropic skills` | document-skills + example-skills bundle | on-demand |
| `claudemem` | `/claudemem` | persistent-memory plugin | not invokable until enabled via `/plugin` |

dataviz: this wave ships no charts — not applicable.

---

### Task 1: Identity entities, migration, InviteService + unit tests

**Files:**
- Modify: `src/Modules/Identity/Domain/AppUser.cs` (+`DateTime? EmailVerifiedAtUtc`, `string? VerificationTokenHash`, `DateTime? VerificationTokenExpiresUtc`)
- Create: `src/Modules/Identity/Domain/Invite.cs` (Id, TenantId, Email, RoleCodes as `List<string>`, TokenHash, ExpiresAtUtc, RevokedAtUtc?, AcceptedAtUtc?, AcceptedUserId?, audit baseline — inline-config style like AppUser, NO xmin)
- Create: `src/Modules/Identity/Application/InviteService.cs` (seam `IInviteRepository` + service; mirror ProvisioningService's one-file shape)
- Modify: `src/Modules/Identity/Infrastructure/IdentityConfigurations.cs` (+Invite config + the two new AppUser columns)
- Create: migration via `dotnet ef migrations add InviteAndVerification` (src/Database) — invite table + app_user columns; NO catalogue change in this task
- Create: `tests/Unit/InviteServiceTests.cs` (fake `IInviteRepository`, mirror ProvisioningServiceTests style)

**Interfaces:**
- Produces: `IInviteRepository { Task<bool> ActiveInviteExistsAsync(Guid tenantId, string email, CancellationToken ct); Task<bool> EmailIsUserAsync(Guid tenantId, string email, CancellationToken ct); Task<IReadOnlyList<Role>> RolesForCodesAsync(Guid tenantId, IReadOnlyList<string> codes, CancellationToken ct); Task<Invite?> FindByTokenHashAsync(string tokenHash, CancellationToken ct); Task<Invite?> FindByIdAsync(Guid tenantId, Guid id, CancellationToken ct); Task<IReadOnlyList<Invite>> PendingForAsync(Guid tenantId, CancellationToken ct); Task AddAsync(Invite invite, CancellationToken ct); Task<AppUser?> FindUserByEmailAsync(Guid tenantId, string email, CancellationToken ct); Task AddUserAsync(AppUser user, IReadOnlyList<(Role Role, UserRole Link)> membership, CancellationToken ct); Task SaveAsync(CancellationToken ct); }` (exact shape may flex as the implementer writes the service — the CONTRACT is the service's public behavior below)
- Produces: `InviteService` with `CreateInviteAsync(tenantId, actor, email, roleCodes)` → `(Invite Invite, string RawToken, string AcceptUrl)`; `RevokeAsync(tenantId, inviteId, actor)`; `PendingAsync(tenantId)`; `AcceptAsync(rawToken, displayName, password, now)` → `(AppUser User, Invite Invite, string RawVerifyToken, string VerifyUrl)`; `IssueVerificationAsync(user, now)` → `(string RawToken, string VerifyUrl)`; `ConfirmVerificationAsync(rawToken, now)`; `UpdateTenantSettingsAsync` lives in Organization (Task 3), NOT here.
- Behavior (spec-pinned): token = `Convert.ToHexString(SHA256.HashData(RandomNumberGenerator.GetBytes(32)))` lowercase comparison against stored hash; acceptUrl base injected via ctor (`IConfiguration`-bound string, default `http://localhost:3101`); invite expiry now+7d, verification expiry now+48h; accept re-checks (tenant,email) uniqueness → `ValidationProblem` field error `email: EMAIL_TAKEN` leaving the invite pending; roles re-resolved at accept — missing role → `ValidationProblem` field error `roleCodes`; password min 8; email shape regex as signup. Audit commands `iam.invite.created/revoked/accepted`, `iam.user.verified`; outbox event `iam.invite.changed.v1` / `iam.user.verified.v1` with aggregate ids.

- [ ] **Step 1: Write failing unit tests** (fake seam): create happy (returns raw token once; stored hash ≠ raw; 7d expiry; audit+outbox staged exactly once each); duplicate-active-invite field error; email-is-user → EMAIL_TAKEN; unknown role field error; accept happy (Active user + roles + invite stamped + verify token issued, user starts UNVERIFIED); accept expired/used/revoked → TOKEN_INVALID; accept email-collision → field error, invite pending; verify happy stamps + clears; verify expired → TOKEN_INVALID; resend invalidates prior token; tenant-settings validation lives in Task 3.
- [ ] **Step 2:** `dotnet test tests/Unit --filter "FullyQualifiedName~InviteService"` → FAIL (types missing).
- [ ] **Step 3:** Implement entity, config, seam, service (the `iam.invite` table migration included).
- [ ] **Step 4:** Same command → PASS.
- [ ] **Step 5:** `dotnet build RMG.slnx` green; commit `feat(identity): invite entity + service (token accept, verification) + migration`.

### Task 2: IAM endpoints + store impl + integration/security/matrix/contract

**Files:**
- Modify: `src/Modules/Identity/Infrastructure/UserRepository.cs` (or new `InviteRepository.cs` — implement the seam against the scoped DbContext)
- Modify: `src/Modules/Identity/Application/PermissionCatalogue.cs` — NO change in this task (invites reuse `iam.user.manage`)
- Modify: `src/Api/Controllers/IamController.cs` (+`POST invites`, `GET invites`, `POST invites/{id}/revoke`, `POST invites/accept` (anonymous), `POST verify` (anonymous), `POST verify/resend` (authed))
- Modify: `src/Database/Seeder.cs` or boot wiring if the accept base URL needs configuration binding (dev default `http://localhost:3101`)
- Test: `tests/Integration/Modules/Iam/InviteEndpointTests.cs` (+6-8 tests), `tests/Security/` (+anonymous probes mirror SignupSecurityTests)
- Modify: `tests/Integration/Modules/PermissionMatrixTests.cs` (RouteProbes: `iam.user.manage` POST `/iam/invites`, GET `/iam/invites`, POST `/iam/invites/{g}/revoke` — the two anonymous routes take NO matrix row, like signup), `tests/Contract/ContractTests.cs` (RequiredPaths += the six routes)
- Refresh: `contracts/openapi/openapi.json` via `scripts/export-openapi.ps1` (NO Bypass flag), same commit

**Interfaces:**
- Consumes: Task 1's service; the anonymous-endpoint pattern (signup minimal-API or `[AllowAnonymous]`-shaped controller action — match how login/signup expose anonymity).
- Produces: the six routes exactly as the spec's API table; response envelopes per spec (`{inviteId, email, expiresAtUtc, acceptUrl}` etc.).

- [ ] **Step 1: Write failing integration tests** — create invite 201 (+acceptUrl one-time, audit+outbox atomic pair); duplicate active invite 422 field error; list pending; revoke 200 + gone from list + re-revoke 422; accept happy (201 + user Active + roles + invite stamped + verifyUrl; NO session artifacts); accept expired/used/revoked → TOKEN_INVALID; accept email-collision → EMAIL_TAKEN field error + invite pending; verify happy stamps (badge flips in a follow-up GET users? users list is Task 4 wire — assert DB row) ; verify expired → TOKEN_INVALID; resend → prior token dead.
- [ ] **Step 2:** Run → FAIL (routes 404).
- [ ] **Step 3:** Implement store + controller actions.
- [ ] **Step 4:** Same command → PASS.
- [ ] **Step 5: Security probes** — accept/verify reachable WITHOUT auth (not 401); junk body → 4xx; mirror SignupSecurityTests. `dotnet test tests/Security` → PASS.
- [ ] **Step 6:** Matrix rows + RequiredPaths + snapshot refresh; `dotnet test tests/Contract` + `--filter PermissionMatrix` → green.
- [ ] **Step 7:** Commit `feat(iam): invite endpoints + email verification (token accept)` and push.

### Task 3: Tenant settings update (Organization) + catalogue 38→39

**Files:**
- Modify: `src/Modules/Identity/Application/PermissionCatalogue.cs` (+`("org.settings.manage", "Manage tenant settings")`; Admin gets it via AllCodes — do NOT add to Merchandiser/Approver GrantSets)
- Modify: Organization service + Contracts (`TenantUpdateRequest(string Name, string DefaultLocale, bool RequireMakerChecker)`; `UpdateSettingsAsync` — Touch + audit `org.tenant.settings.updated` + outbox `org.tenant.settings.changed.v1`; locale ∈ {en,bn} field error; name required ≤80)
- Modify: `src/Api/Controllers/OrgController.cs` (+`PUT tenants/current` `[RequirePerm("org.settings.manage")]`)
- Modify: `tests/Unit` (tenant settings validation — mirror InviteServiceTests seam style), `tests/Integration/Modules/Org/` (+3: happy 200 fields changed + audit/outbox; locale junk 400 field error; merchandiser 403), `PermissionMatrixTests.cs` (+`org.settings.manage` PUT row)
- **Catalogue-count pins (MANDATORY, last wave's lesson):** update `HarnessTests.cs` (2 literals 38→39), `SeedGrantsTests.cs` (Admin count 38→39), `ProvisioningEndpointTests.cs` (perms count 38→39) — grep `38` across tests/Integration to catch all.
- Modify: `contracts/openapi/openapi.json` (refresh) + `tests/Contract/ContractTests.cs` RequiredPaths (`PUT /api/v1/org/tenants/current`)

- [ ] **Step 1: Failing tests first** (unit validation + 3 integration) → FAIL.
- [ ] **Step 2:** Implement catalogue + service + endpoint → PASS.
- [ ] **Step 3:** Pins updated + matrix row + snapshot refresh; `dotnet test tests/Integration --filter "FullyQualifiedName~SeedGrants|FullyQualifiedName~Harness|FullyQualifiedName~Provisioning|FullyQualifiedName~PermissionMatrix"` and `dotnet test tests/Contract` → green.
- [ ] **Step 4:** Commit `feat(org): tenant settings update (+org.settings.manage, catalogue 39)` and push.

### Task 4: Web — Users screen Invites section + verified chips

**Files:**
- Create: `apps/web/src/lib/actions/invites.ts` (`createInvite` (useActionState state `{status, message?, fieldErrors?, acceptUrl?}`), `revokeInvite` (direct call + refresh)) — apiFetch to the Task 2 routes, Bearer cookie pattern as other actions
- Modify: `apps/web/src/components/users/UsersTable.tsx` (verified chip column from a new `emailVerified` field — wire shape: Task 2's user DTOs must include it; if the current UserDto lacks it, extend `src/Api` DTOs in Task 2 or here with a note)
- Modify: `apps/web/src/app/[lang]/(full)/users/page.tsx` (fetch pending invites via `apiFetch("/iam/invites")`, render Invites card above the table; perm `iam.user.manage`)
- Modify: `apps/web/src/lib/i18n/en.ts` + `bn.ts` (`users.invites.*`: title, email, roles, expires, revoke, create, created-link one-time note, empty; `users.verified`/`users.unverified`)
- Test: E2E deferred to Task 7; vitest none (no pure logic)

- [ ] **Step 1:** Wire DTO (`emailVerified`) through `IamController` users list (backend rider — same commit) if absent.
- [ ] **Step 2:** Implement card + chips + actions + dicts.
- [ ] **Step 3:** `cd apps/web && npx tsc --noEmit && npm run build && npm run lint` → green.
- [ ] **Step 4:** Commit `feat(web): users screen invites section + verification chips` and push.

### Task 5: Web — Account page verification + tenant settings cards

**Files:**
- Modify: `apps/web/src/app/[lang]/(full)/account/page.tsx` (fetch self verification status + tenant settings; render two cards)
- Create or modify: verification card (status + "Send verification link" → calls `POST /iam/verify/resend` via a `lib/actions/invites.ts` action; shows the returned `verifyUrl` once in a copyable field; `ALREADY_VERIFIED` → friendly state) — perm: any authed user; Tenant settings card (`org.settings.manage` via `can()`): name input + locale select + maker-checker toggle → `updateTenantSettings` action → refresh
- Modify: dicts (`account.verification.*`, `account.tenantSettings.*`)
- Modify: `apps/web/src/lib/pdm.ts`-style tenant types where needed (Organization DTO wire)

- [ ] **Step 1:** Implement cards + actions + dicts.
- [ ] **Step 2:** Web gates (tsc/build/lint/vitest) → green.
- [ ] **Step 3:** Commit `feat(web): account verification + tenant settings cards` and push.

### Task 6: Web — public invite accept + verify pages + signup banner

**Files:**
- Create: `apps/web/src/app/[lang]/invite/[token]/page.tsx` (blank layout, mirrors signup placement OUTSIDE the (full) shell) + `apps/web/src/components/auth/InviteAcceptForm.tsx` (displayName/password/confirm; client-side requireds; `TOKEN_INVALID` → invalid state with admin-contact hint; `EMAIL_TAKEN` field error; success → login link)
- Create: `apps/web/src/app/[lang]/verify/page.tsx` (reads `?token=`, calls the anonymous verify endpoint once on mount via a server-side action or client fetch; renders verified ✓ / invalid + resend guidance)
- Modify: `apps/web/src/components/auth/SignupForm.tsx` (success shows a copyable verify-link banner + "Continue to dashboard" instead of the bare redirect)
- Modify: dicts (`invite.*`, `verify.*`, `signup.verifyBanner.*`)
- Route-level: the two public pages need NO shell — confirm middleware treats them like `/signup` (public path list)

- [ ] **Step 1:** Implement pages + form + signup banner + dicts.
- [ ] **Step 2:** Web gates → green; route check: boot servers, `/en/invite/<junk>` renders invalid state, `/en/verify?token=junk` renders invalid state (curl + marker strings).
- [ ] **Step 3:** Commit `feat(web): public invite accept + verify pages + signup verify banner` and push.

### Task 7: E2E journeys + a11y + smoke

**Files:**
- Modify: `tests/E2E/screens.spec.ts` or a new `invites.spec.ts` (+3 journeys): (1) invite journey — admin creates invite on Users screen, copies acceptUrl from the one-time field, fresh context opens it, sets name+password, lands, new user visible in users list with Unverified chip; (2) verification journey — signup fresh tenant → copy verify link from banner → open it → badge flips on Account; resend from Account re-arms; (3) tenant settings journey — admin toggles maker-checker → PUT lands → audit viewer shows `org.tenant.settings.updated`; released-style negatives: invalid token page states. In-journey AxeBuilder on the public pages.
- Modify: `tests/E2E/wave1-a11y.spec.ts` (PAGES += `/en/invite/<invalid>` cannot be static — instead in-journey axe covers it; add `/en/users` already swept)
- Modify: `scripts/smoke.sh` (+~8 probes: invite create 201 → accept 201 (fresh user) → dup accept TOKEN_INVALID → verify resend/resend flow → tenant PUT 200/403 probes)
- Modify: `tests/Security/` if Task 2 probes need E2E companions

- [ ] **Step 1:** Journeys + probes implemented.
- [ ] **Step 2:** `npx playwright test` (wide tail, explicit cd) → green (was 128; target ~136+).
- [ ] **Step 3:** `bash scripts/smoke.sh` → green (was 42; target ~50).
- [ ] **Step 4:** Commit `test(e2e): invite/verification/settings journeys + smoke probes` and push.

### Task 8: Wave gate + roadmap

- [ ] **Step 1:** Full gate foreground sequential, explicit cd per segment, real counts read: `dotnet test tests/Unit` / `tests/Integration` / `tests/Security` / `tests/Contract` → `apps/web` build/lint/vitest → full `npx playwright test` → `bash scripts/smoke.sh`. Expected: Unit ~83 / Integration ~253 / Security ~8 / Contract 1 / vitest 27 / E2E ~136 / smoke ~50 — record actuals.
- [ ] **Step 2:** `docs/ROADMAP.md` one-liner (wave landed, counts, deferrals consumed: admin console, invites, verification; remaining deferred list updated).
- [ ] **Step 3:** Commit `docs: admin console + invites + verification wave landed` and push.

## Rulings baked into this plan (executors ledger them as already made)

- Invites reuse `iam.user.manage` (no new invite perm codes); tenant settings get the wave's only new code `org.settings.manage`, Admin-only.
- Invited users and signup admins start UNVERIFIED — badge honesty over convenience; accept response carries a one-time verifyUrl.
- Accept issues NO session; the invitee logs in normally.
- Invite/verify links are dev-mode one-time (raw token only in the creating response); SMTP is a future wave behind the same token model.
- Guard order is state → existence → validation → revision as the modules already stand; new endpoints follow the module they join.
- `AppUser` gains NO xmin this wave (no user-field editing); revisit when profile editing arrives.
