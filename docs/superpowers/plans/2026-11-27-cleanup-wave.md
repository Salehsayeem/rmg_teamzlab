# Cleanup wave — quick login + parked minors (2026-11-27)

Owner-approved design (this session): three parallel implementers in disjoint worktrees
off main @ 9bd1de5, fresh-context reviewer per task, controller merges to main in order
A → B → C, then final whole-branch review, then worktree/branch prune (owner-approved).

## Global Constraints (bind every task; copied from PROJECT_PLAYBOOK.md §4)

- TDD for backend logic: failing test watched first, then minimal code. Suite fully green before any commit.
- One response envelope for success and error, everywhere. Layered architecture (Controller → Service → Repository).
- Security floors: never echo hashes/tokens; permission checks stay server-side; secrets only in gitignored `.env`.
- Forward-only migrations; NO new migrations in this wave (seed data only). No new dependencies (package-lock/csproj refs frozen).
- Do not touch files outside your task's file list (parallel agents share no files — conflicts are merge failures).
- Commit format: conventional commits (`feat:`, `fix:`, `chore:` …) ending with `Co-Authored-By: Claude Code <noreply@anthropic.com>`.
- Verification bar: `dotnet test` suites green from your worktree root (they self-provision scratch DBs via RMG_ENV_FILE — bb1114a); web tasks: `npm run build` + `npm run lint` green in `apps/web` (run `npm install` there first — fresh worktree has no node_modules).
- Windows, bash shell. Repo root is your worktree root. Report path contract: write full report to your report file; return only status (DONE / DONE_WITH_CONCERNS / NEEDS_CONTEXT / BLOCKED), commit hashes, one-line test summary, concerns. You never dispatch subagents; review arrives from the controller.

## Task 1 — Quick login (demo users per role + quick sign-in buttons)

Worktree: `.worktrees/quick-login`, branch `feat/quick-login`, BASE 9bd1de5.
Files you own: `src/Database/Seeder.cs`, new/extended auth seed tests under `tests/`, `apps/web/src/components/auth/LoginForm.tsx`, `apps/web/src/lib/i18n/*` (login section only).

1. **Seeder.cs — split the guard.** Today `SeedAsync` returns early when tenant `TZL` exists, so new seed rows never reach an existing dev DB. Restructure: tenant/org/permission/role creation keeps the early-skip; user + role-grant seeding becomes its own idempotent block that runs regardless of tenant age (lookup by email / (role, permission) before insert). Keep `DefaultAdminPassword` as the password source for all users (hash via the existing `PasswordHasher` pattern).
2. **Seed two demo users** (DisplayName `Merchandiser` / `Approver`, IsActive true, same audit fields as admin):
   - `merchandiser@tzl.demo` → role `Merchandiser`
   - `approver@tzl.demo` → role `Approver`
3. **Wire role grants (catalogue in Seeder.cs `Permissions`):**
   - Admin: full catalogue (unchanged, 21 permissions).
   - Merchandiser (17): `org.read`, `pdm.material.read`, `pdm.material.create`, `pdm.style.read`, `pdm.style.create`, `pdm.style.edit`, `pdm.bom.read`, `pdm.bom.create`, `pdm.bom.edit`, `ord.buyer.read`, `ord.buyer.create`, `ord.buyer.manage`, `ord.order.read`, `ord.order.create`, `ord.order.edit`, `ord.order.confirm`, `audit.read`.
   - Approver (10): `org.read`, `pdm.material.read`, `pdm.style.read`, `pdm.bom.read`, `pdm.style.approve`, `pdm.bom.approve`, `ord.buyer.read`, `ord.order.read`, `ord.order.confirm`, `audit.read`.
   - Grant ensure must be idempotent per (roleId, permissionCode). The stale comment "Merchandiser/Approver grants are wired by the IAM task" gets replaced by the real state.
4. **LoginForm.tsx — quick sign-in.** Convert email/password inputs to controlled state (or refs + explicit submit) and add a "Quick sign in" row below the submit button: three buttons — Admin, Merchandiser, Approver — that fill both fields with the demo credentials and submit through the exact same code path as manual submit (same fetch, same error banner, same redirect). `type="button"`, grouped with `role="group"` + `aria-label`. Credentials: the three emails above, password `Admin#12345` (matches `Seeder.DefaultAdminPassword`; plain constant in the component is fine — demo app).
5. **Fix in passing (same file):** error-banner `details` list uses duplicate-string React keys — key by index (`key={detail + index}` or equivalent).
6. **i18n:** add dict keys under the `login` section, en: `quickLabel: "Quick sign in (demo)"`, role labels `Admin`, `Merchandiser`, `Approver`; bn: `quickLabel: "কুইক সাইন ইন (ডেমো)"`, `অ্যাডমিন`, `মার্চেন্ডাইজার`, `অনুমোদক`. Follow the existing dict shape/type (`Dict["login"]`).
7. **Tests (backend):** new test file(s) pinning: (a) the three users exist and are active after seed; (b) exact grant sets — Admin = all 21 codes, Merchandiser = the 17 listed, Approver = the 10 listed; (c) re-running `SeedAsync` on a seeded DB changes nothing (idempotence: same user count, same grant count); (d) login as `merchandiser@tzl.demo` succeeds and the returned/issued permission set contains `ord.order.create` but NOT `iam.user.manage` (proves the grant→JWT path). Follow the existing integration-test harness patterns (scratch DB, seeder init).
8. Do NOT touch any other web component or dict section (another agent owns them).

## Task 2 — Backend minors (parked nice-to-haves)

Worktree: `.worktrees/be-minors`, branch `feat/be-minors`, BASE 9bd1de5.
Files you own: `src/` EXCLUDING `src/Database/Seeder.cs` and `apps/web` entirely, plus `tests/` (existing test files; do not create files under test paths another agent may own — put new tests beside the ones they extend) and `scripts/export-openapi.ps1` output artifact if checked in.

1. **Logout `Secure` cookie flag** (ledger: login sets it in prod, logout omits). Mirror login's exact mechanism in the logout endpoint; test pinning the attribute parity.
2. **GuardProbeEndpoints registration dev-only** (nice-to-have: probes must not ship in non-DEBUG/prod). Gate at registration with the environment check the house uses (prefer `IsDevelopment()` over `#if DEBUG`). If sibling probe endpoint groups (AuthProbe/DevProbe) already have a gating pattern, follow it.
3. **OpenApiExport.cs ~line 154**: prefer `application/json` response format so the 4 IAM ops stop exporting `text/plain` (Task 15 Important follow-up). If the exported OpenAPI document is a checked-in artifact, regenerate it with `scripts/export-openapi.ps1` and commit the artifact.
4. **`meta.meta` double-wrap** (Task 3 deferred): `Envelope.Of` wraps non-dictionary meta under key `"meta"`, producing `meta.meta` for PageMeta-shaped callers. First read the envelope tests to learn the intended shape, then fix minimally so a non-dictionary meta object does not double-nest; add a unit test pinning both dictionary-meta and object-meta shapes. Verify with grep whether any current caller passes non-dictionary meta; report what you found.
5. **AsNoTracking on Identity read paths**: `UserRepository`/`RoleRepository` reads and the login-path user fetch (AuthUserStore) — add `AsNoTracking()` to reads that return entities never saved back in the same scope. Suite green is the proof; do not chase other modules.
6. **EnvelopeTests WAF disposal** (Task 2 deferred minor): dispose WebApplicationFactory instances (dispose pattern/`using`).
7. **Verify-only (report, don't fix unless trivially broken):** Task 7's two idempotency Important follow-ups — (a) concurrent same-key create race, (b) empty-body 2xx never stored. Check the current IdempotencyFilter code; state in your report whether each is actually closed today, citing file:line.

## Task 3 — Web polish (a11y + parked UI minors)

Worktree: `.worktrees/web-polish`, branch `feat/web-polish`, BASE 9bd1de5.
Files you own: `apps/web/` EXCLUDING `src/components/auth/LoginForm.tsx` and the `login` section of the i18n dict (another agent owns those).

1. **Root redirect**: `/` currently 404s. Add `apps/web/src/app/page.tsx` redirecting to `/en` (pilot default locale; check `src/proxy.ts` for interactions).
2. **Contrast fixes**: in the global stylesheet, `--secondary-foreground` (#fff on #49beff ≈ 2.1:1) and `--destructive-foreground` (#fff on #ef4444 ≈ 3.8:1) get dark foreground swaps (ledger's `#1c2536`-style fix); `hover:text-primary` on ThemeToggle (≈ 3.3:1) → compliant hover style (e.g. `hover:bg-accent`); verify the 404 pages' hover fix from the last wave and mirror it where still missing.
3. **a11y house pass**: `aria-invalid` + `aria-describedby` wiring on field errors across `BuyerForm`, `OrderForm`, `StyleForm`, BOM `AddLineForm`/`CreateBomPanel` (BuyerForm is the house precedent); ReleasePanel: focus trap + Escape-to-close on its alertdialog, replace static ids with `useId` (verify the earlier autoFocus/aria-labelledby fix landed; add what's missing); variant-matrix chip remove: move focus to a sibling chip or the group so focus never drops to body.
4. **Layout/copy minors**: styles list table gets an `overflow-x-auto` wrapper; buyers page failure banner renders styles error copy (`buyersFailed` → correct dict path); stale `NO_LINES` banner on cancel-reopen (reset state); matrix-empty hint copy must say an empty-matrix style cannot be approved (no variant editor in pilot); dashboard recent-orders tile "+" suffix when `PageMeta.nextCursor` non-null (verify first — fix only if missing); OrderForm: problem list hidden until first submit/touch, order-date input styling consistent with sibling inputs, status dropdown localized in bn via `statusLabel`, sparse-matrix cell error names the cell (color/size), Total column labeled/shown on the last row only, line remove button keeps visual size but gets an adequate hit target.
5. **Robustness**: `JSON.parse` of the variants input in the styles action wrapped in try/catch → per-field error (no unhandled throw on crafted input); duplicate-string React keys on error/detail lists (`key={... + index}`) across forms.
6. **Dict hygiene**: grep all dict keys vs usage; remove dead keys from `Dict` type + en + bn (known dead: `boms.title`, `dashboard.recentOrders.hint`, order-form cancel-state field errors + their dict key; report any others found). Do not touch `login` keys.
7. **Docstring honesty** (final-review nice-to-have): buyers/styles create-action idempotency docstrings claim retry-replay but keys are fresh per invocation — reword to claim double-click protection with the server unique-index as backstop, mirroring the Task 22 orders fix (`apps/web/src/lib/actions/`).
8. Verification: `npm install` in `apps/web`, `npm run build` + `npm run lint` green. If the repo has a web unit-test runner configured, add/adjust tests for the JSON.parse guard; otherwise say so. Optional but valuable: one alternate-port boot (web 3110 / api 5110, scratch env via RMG_ENV_FILE like `scripts/smoke.sh`) to screenshot dashboard + styles + boms in light/dark — stop every server afterwards.

## Task 4 — Wave 4: web parked minors (owner-approved cohort, 2026-11-28)

Worktree: `.worktrees/web-w4`, branch `feat/web-w4`, BASE 8c58a24. Files: apps/web only.

1. **Hover-contrast affordances**: `hover:text-primary` (~3.29:1 on white) hover states get a compliant hover treatment (follow the wave-3 ThemeToggle fix pattern, e.g. `hover:bg-accent`): 404 pages' secondary CTA (verify — wave 2 may have fixed one), ReleasePanel cancel, BuyerForm/OrderForm cancel Links, Header/MobileNav/table ghost buttons. Grep `hover:text-primary` to find them all.
2. **ChipEditor fallback focus target**: the chip group's `tabIndex={-1}` div also has `outline-none`, so focus landing there renders no indicator — give it a visible focus style (remove `outline-none`, add a `focus-visible` ring on the group or `focus:` styling).
3. **OrderForm schedule inputs**: date + qty inputs in schedule rows never call `markTouched` — wire them so a half-filled schedule row reveals its problems on first touch of that row's fields.
4. **INVALID_VARIANTS copy**: the styles action's JSON-parse failure reuses the `matrixEmpty` dict copy ("Add at least one color code...") — add a dedicated dict key (Dict type + en + bn, en: "Variants could not be read — enter them as color/size pairs", bn: "ভ্যারিয়েন্ট পড়া যায়নি — কালার/সাইজ জোড়া হিসেবে লিখুন") and use it for that path only.
5. **ReleasePanel Escape/trap coverage**: the dialog's keydown handling only fires while focus is inside the panel; move the Escape (and trap) listener to the dialog container level so it still closes if focus escapes.
Verification: npm install, `next build` + eslint green (cite outputs); no servers.

## Task 5 — Wave 4: backend micro + docs (owner-approved cohort)

Worktree: `.worktrees/docs-w4`, branch `feat/docs-w4`, BASE 8c58a24. Files: `src/Database/Seeder.cs` + existing tests touching it + `docs/01_Plan.md` + README/docs run guide.

1. **Seeder.Permissions**: wave 3 widened it to `public static (string, string)[]` (mutable public surface, test seam). Make it `public static IReadOnlyList<(string Code, string Description)>`; SeedGrantsTests must stay green unchanged (it iterates/asserts against `Seeder.Permissions`).
2. **Plan-doc catch-up**: `docs/01_Plan.md` — mark the shipped plan's outstanding checkboxes done with evidence pointers (the ledger `.superpowers/sdd/01_Plan/progress.md` is authoritative), add a short done-log table for post-ship wave 2 (bb1114a) and wave 3 (8c58a24) with dates/commits, and a pause/resume banner noting the current state (main @ 8c58a24, wave 4 in flight).
3. **Seed-rotation note**: a short "Before any shared deploy" note in the run docs/README: the seeded demo logins share `Admin#12345` (overridable via `Seed__AdminPassword` / `Seed:AdminPassword` config, and the web quick-login buttons hardcode it) — rotate before exposing beyond localhost. README.md may be UTF-16/binary-ish (owner rewrote it) — prefer `docs/` for the note; touch README only if it parses as text.
Verification: `dotnet build` + the Integration test project green; docs changes cite ledger/commits accurately (no invented facts).

## Task 6 — Wave 4: E2E logged-in bare-root case

Worktree: `.worktrees/e2e-w4`, branch `feat/e2e-w4`, BASE 8c58a24. Files: `tests/E2E/` only.

1. **New case**: after a successful login, navigate to bare `/` and to `/en` and `/bn` directly; assert each lands on `/{lang}/dashboard` (signed-in chain — the wave-3 I-F1 regression this pins). Follow the existing spec patterns in `tests/E2E/flow.spec.ts` (selectors, session handling, production `next start`).
2. **Do NOT run the full suite or boot servers** — the machine killed the last E2E boot on memory pressure. Typecheck/list instead (`npx playwright test --list` or `tsc --noEmit` per the repo's setup) and let the controller run the full suite on merged main after this wave merges.
Verification: case listed by playwright and typechecks; cite output.
