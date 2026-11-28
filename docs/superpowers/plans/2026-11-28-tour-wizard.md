# Plan: first-run guided tour wizard (new-user UI guide) — 2026-11-28

## Context

Owner requested a full in-app UI modal user guide for new users: step-by-step, telling them where to go and what to insert, and chose the step-by-step wizard style (over spotlight highlights) and the fan-out execution. Design approved in chat. Owner's standing mode: autonomous completion, parallel subagents.

BASE for all tasks: `53d54ac` (main).

## Global Constraints

(Identical to the parked-minors plan: Fable trailer, apps/web/AGENTS.md Next.js warning — read docs under node_modules/next/dist/docs before web code, never commit AGENTS.md; no new dependencies; every UI string keyed in en+bn; agent ports API 5101 / web 3101, servers stopped after; boots detached to log files, sequential/foreground, memory-reap machine; worktree needs repo-root `.env` copied in for anything touching dotnet.)

## Task 1: Tour wizard component + wiring (feat/tour-web)

**Files:** `apps/web/src/components/tour/TourModal.tsx` (new); `apps/web/src/components/shell/Header.tsx`; `apps/web/src/components/icons.tsx`; `apps/web/src/lib/i18n/en.ts`; `apps/web/src/lib/i18n/bn.ts`.

**Component:** a client wizard dialog following the house alertdialog pattern (ReleasePanel, BomForms.tsx:235-273 — document-level Escape with cleanup, Tab trap, focus restore to the trigger on close). Centered card: `dict.tour.title` header with step counter and close ✕, body (title + bullet list per step), progress dots, footer with Skip tour / Back / Next, and on steps with a destination a primary **Go to X →** action that is a plain `<a href>` whose onClick closes the tour (full navigation, matching the mobile-nav links).

**Steps (9):** 1 welcome; 2 dashboard orientation; 3 create buyer (fields: code, name, country, currency — copy the EXACT labels from the live `dict.buyers.form`); 4 create style + variants; 5 approve style; 6 BOM: create, add line, release; 7 capture order (variant quantities); 8 confirm order + stale-revision note; 9 done + "reopen anytime via the ? button". Mention the seeded demo rows (BUY-001, STY-001, ORD-001) in the relevant steps. Field names must match the real form dicts — read `en.ts` buyers/styles/orders sections before writing copy. bn.ts is a faithful translation, not a transliteration.

**Wiring:** Header renders a help icon button (new `HelpIcon` in icons.tsx) that opens the tour; a `useEffect` on mount auto-opens the tour once per browser when `localStorage["rmg-tour-done"]` is unset (same convention as `THEME_STORAGE_KEY = "rmg-theme"`); closing via finish or skip sets the flag. Header is on every signed-in page, so no cross-component state.

**Expected:** `npm run build` green, `npm run lint` 0 errors / same 4 pre-existing warnings; every `tour.*` key exists in BOTH dicts (compile-enforced via Dict type).

**Commit:** `feat(web): first-run guided tour wizard (en/bn)`.

## Task 2: E2E pin for the tour contract (feat/tour-e2e)

**Files:** `tests/E2E/tour.spec.ts` (new only; no web app code — Task 1 owns the feature).

**Contract to pin:** (1) fresh browser state on the first signed-in page → the tour dialog is visible (auto-open); (2) Next advances steps and the counter updates; (3) the buyers step's "Go to Buyers" navigates to `/en/buyers` and the tour is closed; (4) Skip sets the flag: after skip, a page reload does NOT re-open the tour; (5) the header help button re-opens the tour after it was dismissed. Mind storage isolation: the harness storage state (cookies/localStorage) is shared — clear `rmg-tour-done` or use a fresh context where the test needs a truly first-run state; `workers: 1` ordering conventions apply.

**Expected RED at BASE:** every tour assertion fails because the dialog does not exist (locator-not-found, not timeout) — capture the failing output; the feature lands in Task 1, green proven at the controller gate on merged main.

**Commit:** `test(e2e): pin first-run tour wizard contract (RED pending web feat)`.

## Pre-flight scan

| Pair | Shares | Finding → Ruling |
|---|---|---|
| W1 × W2 | tour DOM contract | W1 produces dialog + help button + localStorage flag; W2 consumes. Contract pinned in both briefs (dialog visibility, flag key `rmg-tour-done`, help button). Merge order W1 before W2's green gate. |
| W1 × i18n | dict files | Only W1 touches dicts (new `tour` section both langs). No conflict. |
| W2 × harness | STATE_FILE storage | localStorage in storageState could suppress auto-open in later tests — W2 must isolate explicitly (brief calls it out). |

## Review Focus (final whole-branch review)

1. Dialog pattern fidelity (Escape/trap/restore vs ReleasePanel), no focus leak on navigation close.
2. Auto-open flag logic cannot trap a user (any close path sets the flag; flag never blocks reopen via button).
3. Dict parity en/bn for all tour keys; step copy matches real form labels.
4. E2E storage isolation: tour tests cannot leak the flag into or from other specs.
