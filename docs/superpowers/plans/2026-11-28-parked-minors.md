# Plan: parked-minors wave (post-wave-4 residual backlog) — 2026-11-28

## Context

Waves 3+4 of the cleanup wave landed at main `3ed715c` (all suites green: 107 .NET + web build/lint + E2E 20/20 + smoke 18/18). The cleanup-wave ledger parked a set of deferred minors and one owed item. This plan executes every actionable parked item; the owner-ratified architectural deferrals (R-CW-5/R-CW-11) and the deploy-gated seed rotation stay parked. Dispatched as 4 parallel worktree implementers per the owner's explicit order (R-CW-0 precedent).

BASE for all tasks: `3ed715c` (main).

## Global Constraints

- Commit trailer on every commit: `Co-Authored-By: Claude Fable 5.1 <noreply@anthropic.com>`.
- Agent verification boots use API port **5101** / web port **3101**; owner interactive standards are 3000/5000. Servers are stopped after use.
- Windows machine gotchas: `dotnet`/`next` launch with cwd = project dir; env isolation via `RMG_ENV_FILE` only; E2E uses production `next start`; boot servers detached to log files, run boots foreground/sequential (background shells get memory-reaped on this machine).
- `apps/web/AGENTS.md`: this Next.js version is NEWER than training data — read the relevant guide under `apps/web/node_modules/next/dist/docs/` before writing web code. Never commit AGENTS.md changes.
- No new dependencies. i18n: every UI string keyed in en+bn (this plan adds none).
- .NET test projects: `tests/Unit`, `tests/Contract`, `tests/Integration`, `tests/Security` — integration tests need no external services (WebApplicationFactory).

## Task 1: MobileNav drawer focus management + flat-meta accessors (feat/web-nav)

**Files:** `apps/web/src/components/shell/MobileNav.tsx`; `apps/web/src/app/[lang]/(full)/buyers/page.tsx`; `apps/web/src/app/[lang]/(full)/orders/page.tsx`; `apps/web/src/app/[lang]/(full)/dashboard/page.tsx`.

**Item 1a — port the ReleasePanel dialog pattern to MobileNav.** The cleanup-wave final review deferred: "MobileNav drawer has the same escaped-focus bug ReleasePanel just got fixed." MobileNav already has container-level Escape (`onKeyDown` on the overlay, MobileNav.tsx:95-97) and focus-restore to the hamburger (restoreFocusRef, :55-63), but **no focus trap**: Tab from the last drawer link moves focus into the underlying page while the aria-modal drawer stays open — and once focus has escaped, Escape stops working. Port the ReleasePanel keydown pattern from `apps/web/src/components/boms/BomForms.tsx:235-273`: while `open`, a document-level `keydown` listener with cleanup; **Escape** closes via the existing `close()` (focus-restore already works); **Tab/Shift+Tab** wraps focus within the drawer's focusable elements (query the drawer element — add a `panelRef` to the `#mobile-nav-drawer` div the way ReleasePanel does; focusables = `a[href], button:not([disabled]), [tabindex]:not([tabindex="-1"])` or the exact selector ReleasePanel uses). Remove the now-redundant container `onKeyDown` (document listener supersedes it — same as ReleasePanel). Comment only the why: alertdialog semantics, one line.

**Item 1b — remove the dead `meta.meta ?? meta` fallbacks.** The wave-3 envelope flatten made them dead (3 sites, 4 accessors):
- `buyers/page.tsx:38-39` and `orders/page.tsx:38-39`: `(meta.meta ?? meta)` → `meta`, and rewrite the two-line comment (currently "…the `meta.meta ?? meta` accessors are now-tolerated legacy fallbacks.") to state flat truth without the fallback clause.
- `dashboard/page.tsx:110-112, 117-118`: same for `(b.meta.meta ?? b.meta)` and `(o.meta.meta ?? o.meta)`; rewrite the comment likewise.

**Expected:** `npm run build` green in `apps/web`; `npm run lint` 0 errors (4 pre-existing warnings tolerated). No web unit-test runner exists (house fact) — the E2E pin for 1a is Task 3.

**Commit:** `fix(web): MobileNav drawer focus trap + flat-meta accessors`.

## Task 2: SeedGrantsTests — pin demo-user role membership (feat/test-grants)

**Files:** `tests/Integration/Auth/SeedGrantsTests.cs` (only this file is committed).

**Background:** the wave-3 task-1 review deferred: "SeedGrantsTests upgrade-path test omits UserRole membership assert (regression would surface via JWT test only)." The `Reseed_OnOldGuardDb_RestoresUsersAndGrants` test deletes demo users, their UserRole rows and grants, reseeds, then asserts users + grants — but never asserts each demo user is a **member of their role** again. Grants-by-role passes even with zero memberships; only the merchandiser JWT test would notice.

**Steps:**
1. Strengthen `Reseed_OnOldGuardDb_RestoresUsersAndGrants`: after the reseed, query `AppUser` join `UserRole` join `Role` for the three demo emails and assert exact email→role-code mapping (admin@tzl.demo→Admin, merchandiser@tzl.demo→Merchandiser, approver@tzl.demo→Approver). Follow the file's existing query style (`GrantsByRoleAsync` pattern).
2. **Prove the assert bites (mutation RED):** with the assert in place, temporarily comment out the demo-user UserRole-ensure lines in `src/Database/Seeder.cs` (NOT committed), run `dotnet test tests/Integration --filter SeedGrantsTests` and watch the strengthened test FAIL on the membership assert; restore Seeder.cs, re-run, watch all pass.
3. Run the full Integration suite: `dotnet test tests/Integration` → 78/78.
4. Commit only the test file.

**Expected:** mutation run fails on the new assert; clean run passes filter (5 tests) and Integration 78/78; `git status` shows no Seeder.cs change in the commit.

**Commit:** `test(integration): pin demo-user role membership on the reseed upgrade path`.

## Task 3: E2E pin for the MobileNav drawer focus contract (feat/e2e-nav)

**Files:** `tests/E2E/nav-focus.spec.ts` (new file only; do NOT touch any web app code — Task 1 owns the fix).

**Contract to pin (agreed with Task 1):** at a mobile viewport (390×844), signed in on `/en/dashboard`:
1. Clicking the header hamburger opens the drawer (drawer visible, `aria-expanded=true`).
2. **Trap:** Tabbing from the last focusable inside the drawer wraps focus back inside the drawer (focus never lands outside `#mobile-nav-drawer` while it is open). Test at least the wrap from last→first.
3. **Escape:** pressing Escape closes the drawer and returns focus to the hamburger button (`aria-expanded=false`, the trigger button is `document.activeElement`).

**Steps:**
1. Read `tests/E2E/playwright.config.ts`, `harness.ts`, and `flow.spec.ts` for the sign-in and boot conventions (reuse the harness login helper; quick-login or seeded credentials are both fine).
2. Write the spec (reuse selectors/styles from flow.spec.ts).
3. Boot API 5101 + web 3101 per config (global-setup does the `db reset`; production `next start` for web), run `npx playwright test nav-focus.spec.ts` against BASE.
4. **Expected RED:** assertions 1 and 3 PASS at BASE (container Escape + focus-restore already exist); the **trap assertion 2 FAILS** — this reproduces the deferred bug. Capture the failing output in the report. Do not make it pass (the fix is Task 1's, verified at the controller gate on merged main).

**Boot discipline:** servers detached to log files, boots sequential/foreground, stop both servers after the run.

**Commit:** `test(e2e): pin MobileNav drawer focus contract (trap RED pending web fix)`.

## Task 4: docs minors — banner, done-log, agent ports (feat/docs-w5)

**Files:** `docs/01_Plan.md`; `README.md`.

1. **Banner flip** (`docs/01_Plan.md:6`): the pause/resume banner still says wave 4 "is in flight from 8c58a24". Rewrite the parenthetical to: wave 4 landed at `46df7ea` (plan committed `3ed715c`), all suites green on merged main (107 .NET + E2E 20/20 + smoke 18/18); ledger pointer `.superpowers/sdd/2026-11-27-cleanup-wave/progress.md` stays.
2. **Wave-4 done-log row** (`docs/01_Plan.md` Done log table): add a row after Wave 3 — commits `469439b` (Seeder.Permissions sealed), `f099929` (docs catch-up + seed-rotation note), `9dda8b5` (E2E bare-root pin), `8c40bad` (web parked minors), merges `05566b6`/`de757b0`/`46df7ea` — verify each subject with `git log --oneline` before writing; one-line "what landed" in the table's style.
3. **Done-log commit-cell granularity** (task-5 review minor): split the Wave-3 row's six-commit cell (`5111479, 18fab6d, e8af688, f6a5b63, 57deaab, 8c58a24`) into one row per commit with its actual subject (read `git log --oneline 5111479^..8c58a24 --merges --first-parent main` — use real subjects, not guesses). Keep the table's columns.
4. **README agent-ports note** (`README.md` service-URL table area, ~line 45): add one sentence after the table: automated/agent verification runs the stack on API **5101** / web **3101** (per `docs/01_Plan.md`), while the interactive owner ports remain 3000/5000. Do not duplicate the seed-rotation note (already present).

**Expected:** every commit hash + subject in the doc matches `git log` output exactly; markdown tables stay valid.

**Commit:** `docs: wave-4 banner flip + done-log granularity + agent-ports note`.

## Pre-flight scan

| Pair | Shares | Finding → Ruling |
|---|---|---|
| T1 × T3 | MobileNav behavior | T1 produces trap; T3 consumes. Contract pinned identically in both briefs (Tab stays inside drawer; Escape closes; focus → hamburger). Merge order T1 before T3's green gate. |
| T1 × dict files | none | T1 adds no strings — no dict hunks possible. |
| T2 × T3 | none | tests/Integration vs tests/E2E; Seeder mutation is reverted, never committed. |
| T4 × all | none | docs/01_Plan.md + README only; hashes read from git log, not from in-flight branches. |
| T1 self | — | Container onKeyDown removal → document listener with cleanup: same lifecycle as ReleasePanel (BomForms.tsx:271-272). Consistent. |
| T3 self | — | RED expectation matches BASE code: container Escape (MobileNav.tsx:95-97) + focus-restore (:55-63) exist; no trap. Assertion 2 fails, 1 and 3 pass. |
| T2 self | — | Mutation RED order: assert first, mutate Seeder, watch fail, restore. Commit carries only the test file. |

## Review Focus (final whole-branch review)

1. **Trap correctness in the drawer context** — ReleasePanel's pattern ported to a component whose focusables are plain `<a href>` links; check the wrap logic, listener cleanup on unmount/close, and no double-close when Escape is held (keydown repeat).
2. **`meta.meta` removal is type-safe** — `meta` at the 3 sites is already the flat PageMeta; verify no remaining `meta.meta` consumers anywhere in apps/web/src.
3. **Co-open Escape hazard** — document-level listeners in both ReleasePanel and MobileNav: both close on one Escape when co-open (contrived; accepted per prior review). Confirm no NEW hazard (e.g., MobileNav Escape also closing something else) beyond the accepted observation.
4. **E2E pin resilience** — nav-focus.spec.ts assertions are behavior-level (roles/aria-state, not class names); no flaky timing (no fixed sleeps where awaitable state exists).
