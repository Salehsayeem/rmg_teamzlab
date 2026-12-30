# Frontend Waves (SMP → ENG → SHP screens) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Screen the three landed backends — sampling (SMP), production (ENG), shipment (SHP) — following the owner's binding ordering: ALL backend APIs first (done: sampling @ plan `2026-11-30-sampling-backend.md`, production @ `2026-11-30-production-backend.md`, shipment mid-landing @ `2026-12-01-shipment-backend.md`), THEN frontend pages ONE BY ONE — for each page: build → route check against the live API → design/UX confirm before the next page.

**Architecture:** Web-only waves. Zero backend changes (the SHP wave lands its own backend; its pages here carry **PENDING-SHIPMENT** tags and a reconcile step). Every page mirrors the costing stack — the house pattern: `components/costing/*` (list states, capture form, detail actions), `app/[lang]/(full)/…` pages, `lib/actions/*` server actions, `lib/i18n/{en,bn}.ts` dicts, `components/shell/nav.ts` registry. Per module: scaffold (types + nav + icon + dict skeleton) → list → capture form → detail with state-dependent actions.

**Tech Stack:** Next.js 16 / TS / Tailwind v4 / vitest; Playwright; `scripts/smoke.sh`. No new dependencies (standing ruling).

**Spec:** house patterns to copy verbatim: `CostingStates.tsx` (skeleton/empty/error/badge trio + `DEFAULT_PAGE_SIZE`/`NO_CURSOR`/href helper), `costing/page.tsx` (keyset list, four UI states, streaming Suspense child), `CostingForm.tsx` + `new/page.tsx` (reference-data selects, action-state form), `CostingActions.tsx` (decision panel, dialogKeys discipline, banner keyed by problem code), `lib/actions/costing.ts` (can() re-check, ApiError code → dict-key mapping, redirect-outside-try), `CostingStatusBadge`/`statusLabel` (badge tints), `ApproveButton` (disabled + title hint when unpermitted).

## Binding rulings (ledger these on execution)

- **R-FE-1 order:** Sampling first (backend oldest unscreened, landed 2026-11-30), production second, shipment last (backend newest + still landing). Within each module: list → form → detail, the costing progression — the list proves read/wire shapes, the form proves write shapes, the detail carries the decision actions.
- **R-FE-2 routes/nav:** pages at `/{lang}/sampling`, `/{lang}/production`, `/{lang}/shipment`; NAV rows appended in `components/shell/nav.ts` gated by the module's read perm (`smp.round.read` / `eng.order.read` / `shp.shipment.read`) — nav gating is perm-driven server-side, no Sidebar edit.
- **R-FE-3 every action gated twice:** UI hides/disables on `can()` (lib/perm.ts), the server action re-checks `can()` before touching the API (costing action discipline). No action exports without the re-check.
- **R-FE-4 dicts both languages, compile-pinned:** every key lands in `lib/i18n/en.ts` AND `lib/i18n/bn.ts` in the same commit — `Record<Lang, Dict>` in getDict.ts fails the build on parity drift. bn strings are real Bangla; business codes stay Latin LTR (`dir="auto"` on code cells, house pin).
- **R-FE-5 badges:** per-module status badge mirroring `CostingStatusBadge` tint map; unknown status → neutral (never crash). Tints: Draft `bg-muted` neutral everywhere; in-flight states warning (`bg-lightwarning`/`bg-warning`): Sent, Dispatched; terminal-good success: Approved, Released, Delivered; terminal-bad error (`bg-lighterror`/`bg-error`, new tint combo — justify in review): Rejected.
- **R-FE-6 no revision-guard UI on decision commands:** sampling send/approve/reject, production release, shipment dispatch/deliver are xmin-guarded only (module rulings R-SMP-5/R-ENG-3/R-SHP-3) — no `expectedRevision` body, one fresh `Idempotency-Key` per attempt is harmless but no replay contract exists; the 409 (`*_REVISION_CONFLICT`) surfaces as a refresh banner (costing conflict-banner pattern, minus the refetch-revision affordance unless the code matches `*_REVISION_CONFLICT`).
- **R-FE-7 reference data degrades:** detail/form pages fetch display labels (style versions via `GET /pdm/styles`, materials via `GET /pdm/materials`, facilities via `GET /org/facilities`, orders via `GET /ord/orders`) — a perm gap on reference data degrades to raw ids (costing detail pattern), never blocks the primary read.
- **R-FE-8 states trio duplicated per module:** `EmptyState`/`ErrorState`/skeleton are small and the house already duplicates them per module (`OrderStates` mirrors `CostingStates`) — new modules mirror too; the only shared import is `statusLabel` from `components/styles/StatusBadge.tsx`. Do NOT refactor shared UI in this plan.
- **R-FE-9 SHP pages carry PENDING-SHIPMENT:** Tasks 11–15 execute only after the shipment backend wave lands (contract `ShipmentDto`/`ShipmentCreateRequest` pinned here matches `src/Modules/Shipment/Contracts/ShpDtos.cs` as of 2026-12-01); Task 15 step 1 reconciles tags against the landed surface before any SHP page boots.

## Global Constraints

- Mirrors the costing plan's Global Constraints. Frontend-specific:
- bn + en dicts both get the keys in the same commit (R-FE-4); no hardcoded UI strings in components.
- Every action gated by `can()` in the component AND re-checked in the server action (R-FE-3).
- No new dependencies without an explicit owner ruling (none anticipated: house stack covers everything).
- Conventional Commits + `Co-Authored-By: Claude Fable 5.2 <noreply@anthropic.com>` (owner's standing order). Commit + push each gate-green page/wave to `origin main` without asking.
- Gate per wave: `npm run build` + `npm run lint` + `npm test` (vitest, apps/web) + `npx playwright test` (tests/E2E) + `bash scripts/smoke.sh`. Per machine note: stop dev servers before rebuilding (bin DLL locks); run gates foreground in pieces; orphan ports 5101/3101 after hard kills get cleaned.
- Route check mechanics per page: boot API 5101 + web 3101, sign in as the demo roles, visit the page, curl assert 200 + marker string, screenshots en/bn × light/dark, stop servers, design/UX confirm, then commit.

## Review Focus

1. **Design/UX bar (a page must pass ALL before landing):** four UI states present and reachable (loading skeleton in a Suspense boundary, empty with perm-gated New action, error with retry link, rows with keyset prev/next); status badge tint matches R-FE-5 and never shows a raw key when the dict has a label; perm-gated controls are hidden (list New) or disabled-with-`title` hint (detail actions, `ApproveButton` pattern); decision panels keep focus (claimOverlay/isTopmost/releaseOverlay — Escape unwinds, no focus yank between co-open overlays); banners keyed by stable problem code with details list (`role="alert"`); bn route renders Bangla labels with Latin codes LTR (`dir="auto"`); axe: no Serious/Violation; contrast passes light AND dark; screenshots reviewed per web-design-guidelines + impeccable/tasteskill bar — section-per-screen, one system, no slop.
2. **Per-wave route check:** every page's URL hit against the live API-backed web (5101/3101), in en AND bn, asserting the page renders demo-seed rows (SMP-001 Sent, PRO-001 Released, SHP-001 Dispatched once landed) — not just a 200; nav link visible for the seeded roles and absent for a read-less role (PermissionMatrix-tested codes, UI-side pin).
3. **Error-key completeness:** every stable problem code each endpoint can emit has a dict key and an action mapping branch (grep the module service's `throw new` set against the action's if-chain — review diffs the two lists).
4. **Wire-shape drift:** the `lib/{module}.ts` DTO types mirror the C# contracts field-for-field (camelCase); reviewer diffs type vs `*Dtos.cs` record per module (the costing lesson: nullable line material shipped wrong once).
5. **State-gated actions:** buttons render only for the state that allows the command (Draft → send / release / dispatch; Sent → approve/reject; Dispatched → deliver) and a stale tab's wrong-state click surfaces `INVALID_STATE` as a banner, not a crash.

---

## Wave overview (order + reasoning)

| # | Wave | Pages | Reasoning |
|---|------|-------|-----------|
| 1 | Sampling (SMP) | scaffold, list, new, detail+actions | Backend oldest unscreened (landed 2026-11-30 before production); decisions trio (send/approve/reject) is the richest action surface — landing it first settles the decision-panel pattern production and shipment copy. |
| 2 | Production (ENG) | scaffold, list, new, detail+release | Same shape as sampling minus one action; the sampling pattern drops in nearly verbatim — cheapest second wave. |
| 3 | Shipment (SHP) | scaffold, list, new, detail+dispatch/deliver | Backend mid-landing (PENDING-SHIPMENT); page set goes last so the reconcile step sees the landed contract. Two-gate action split (dispatch = decision, deliver = operational) exercises R-FE-6 on a new perm (`shp.shipment.edit` for deliver). |
| 4 | Close-out | roadmap ledger | Ledger the waves; mention deferred (onboarding UI + provisioning API, CI, locale negotiation, seed rotation — explicitly NOT in this plan). |

---

### Task 1: Sampling scaffold — types, nav, icon, dict skeleton, states trio (no page)

**Files (all under `apps/web/src`):**
- Create: `lib/sampling.ts` — wire types mirroring `SamplingRoundDto` (camelCase): `{ id: string; code: string; styleVersionId: string; roundType: string; status: "Draft" | "Sent" | "Approved" | "Rejected" | string; revision: number; requestedAtUtc: string; sentAtUtc: string | null; decisionAtUtc: string | null; notes: string | null; rejectReason: string | null }`, `SamplingRoundCreateRequest { code?; styleVersionId; roundType?; notes? }`, `SamplingRoundRejectRequest { reason }`, and `ROUND_TYPES = ["Proto", "Fit", "SizeSet", "PreProduction", "Shipment"]` (mirror of the service's array)
- Modify: `components/shell/nav.ts` (+ `{ href: "/sampling", dictKey: "sampling", icon: SamplingIcon, perm: "smp.round.read" }` after costing)
- Modify: `components/icons.tsx` (+`SamplingIcon` — needle/layer stroke icon in the house `Svg` wrapper)
- Modify: `lib/i18n/en.ts` + `lib/i18n/bn.ts` (+`nav.sampling`; +`sampling.*` skeleton: title, subtitle, table.*, status.*, roundTypes.*, form.*, actions.*, errors.*, states.* — keys now, bn+en together)
- Create: `components/sampling/SamplingStates.tsx` — `SamplingSkeleton` + `EmptyState` + `ErrorState` (mirror `CostingStates.tsx` trio, R-FE-8), `SamplingStatusBadge` (tints per R-FE-5; `statusLabel` import from `components/styles/StatusBadge.tsx`), `samplingHref(lang, pageSize, cursor?, hist?)` (mirror `costingHref`), re-export `DEFAULT_PAGE_SIZE`, `NO_CURSOR` values as local constants (copy, 2-line values — R-FE-8)

**API surface consumed:** none yet (read-only types). Permissions referenced: `smp.round.read`.

- [x] **Step 1:** Implement the files above; `npm run build` (apps/web) → green (dict parity enforced by the `Dict` type).
- [x] **Step 2:** Route check: boot 5101/3101 — nav shows Sampling only for roles with `smp.round.read` (merchandiser/approver/admin); no page yet (nav link 404s until Task 2 — acceptable within the wave, land Tasks 1+2 together if the gap bothers review).
- [x] **Step 3:** Commit `feat(sampling): sampling module scaffold — wire types, nav, icon, dict skeleton`.

### Task 2: `/{lang}/sampling` — rounds list

**Files:**
- Create: `app/[lang]/(full)/sampling/page.tsx` (mirror `costing/page.tsx` exactly: streaming child owns searchParams+cookies+fetch inside Suspense; keyset pagination `pageSize`/`cursor` + `hist` stack via `samplingHref`; four UI states; New button gated `can("smp.round.create")`)

**API surface consumed:** `GET /api/v1/smp/sampling-rounds?pageSize=&cursor=` (`smp.round.read`) → `Envelope<SamplingRoundDto[]>` + flat `meta.nextCursor`. Row render: code (link to detail), roundType (`d.roundTypes[...]`), status badge, requestedAtUtc date. Table columns mirror costing (5 cols max).

**Reuse:** `apiFetch` (Envelope unwrap), `can()`, `getDict`/`isLang`, `SamplingStates` trio, `DEFAULT_PAGE_SIZE`/`NO_CURSOR`, `samplingHref`, `Instant`/Suspense structure of `costing/page.tsx`, `PlusIcon`/`InboxIcon`/`AlertIcon`/chevrons.

**i18n:** `sampling.table.{code,roundType,status,requested}`, `sampling.states.*`, `sampling.newSampling` (+ bn mirrors).

**E2E touchpoints:** `screens.spec.ts` += nav-link probe + demo row probe (SMP-001 visible for merchandiser, list empty-state for a read-less role via harness role switch); `screenshots.spec.ts` += `/sampling` × en/bn × light/dark.

**Design/UX confirm:** per Review Focus 1 — skeleton→rows stream, badge tint Sent=warning on SMP-001, prev/next disabled states, bn labels + Latin code `dir="auto"`.

- [x] **Step 1:** Implement page; `npm run build` + `npm run lint` → green.
- [x] **Step 2:** Route check: boot servers; en + bn `/sampling` shows SMP-001 (Fit, Sent badge); curl assert 200 + `SMP-001`; screenshots ×4.
- [x] **Step 3:** Design/UX confirm vs Review Focus 1 → fix or pass.
- [x] **Step 4:** Commit `feat(sampling): sampling rounds list page`.

### Task 3: `/{lang}/sampling/new` — create round capture form

**Files:**
- Create: `components/sampling/CreateRoundPanel.tsx` (client; mirror `CostingForm.tsx` scale — small form: code (optional), style-version select over Approved versions, round-type select over `ROUND_TYPES`, notes textarea; `useActionState` + hidden `idempotencyKey`; field errors under inputs, banner on rule errors)
- Modify: `lib/actions/sampling.ts` (Create — see Interfaces)
- Create: `app/[lang]/(full)/sampling/new/page.tsx` (mirror `costing/new/page.tsx`: back link, header, Suspense + `can()` gate → `ErrorState`, reference fetch `GET /pdm/styles` → Approved-version options `{style.code} · v{n}`)
- Modify: `lib/i18n/en.ts` + `bn.ts` (+`sampling.form.*` full set)

**Interfaces:** `createSamplingRound(lang, prevState, formData): Promise<SamplingActionState>` — gated `can("smp.round.create")`; `POST /api/v1/smp/sampling-rounds` with `Idempotency-Key` (costing `idemKey` discipline); success → `redirect(/{lang}/sampling/{id})` outside try. ApiError branches: `VALIDATION_FAILED` (fieldErrors → inputs; junk roundType lands here), `SMP_ROUND_CODE_TAKEN` (fieldError code), `STYLE_VERSION_NOT_APPROVED` (banner), else generic/network.

**API surface consumed:** `POST /api/v1/smp/sampling-rounds` (`smp.round.create`); reference `GET /pdm/styles` (degrades per R-FE-7).

**E2E touchpoints:** `screens.spec.ts` += form reachable + submit happy path creates a round and lands on detail (harness merchandiser); validation probe (empty roundType → field error, no nav).

**Design/UX confirm:** labels/required marks/aria per costing form; field-error focus handling; bn form labels.

- [x] **Step 1:** Vitest first: extend pure-logic coverage only if a helper earns it (round-type/payload assembly) — `lib/sampling.test.ts`; FAIL → implement → PASS (`npm test`).
- [x] **Step 2:** Implement panel + action + page; build + lint → green.
- [x] **Step 3:** Route check: create round round-trips live (new code SMP-T1 appears on detail); junk type → per-field error; screenshots ×4.
- [x] **Step 4:** Design/UX confirm.
- [x] **Step 5:** Commit `feat(sampling): create sampling round capture form`.

### Task 4: `/{lang}/sampling/[id]` — round detail + send/approve/reject actions

**Files:**
- Modify: `lib/actions/sampling.ts` (+`sendSamplingRound(lang, id)` gated `smp.round.edit`; +`approveSamplingRound(lang, id)` / `rejectSamplingRound(lang, id, reason)` gated `smp.round.approve`; no expectedRevision — R-FE-6; 409 `SMP_ROUND_REVISION_CONFLICT` → conflict banner state)
- Create: `components/sampling/SamplingActions.tsx` (client; mirror `CostingActions.tsx`: Draft → Send button; Sent → Approve button + Reject panel (reason textarea required — client-side required + server fieldError); Approved/Rejected → no actions; disabled+`title` hint without perm (`ApproveButton` pattern); banners keyed by `INVALID_STATE` / `MAKER_CHECKER_VIOLATION` / conflict; dialogKeys claim/release on the reject panel)
- Create: `app/[lang]/(full)/sampling/[id]/page.tsx` (mirror `costing/[id]/page.tsx`: `instant = false`, GUID guard → notFound, 404 → notFound, fetch failure → ErrorState; facts dl: code, version label via `/pdm/styles` (degrade per R-FE-7), roundType, notes, timestamps; `rejectReason` callout in error tint when Rejected; status badge in header; `<SamplingActions/>`)

**API surface consumed:** `GET /api/v1/smp/sampling-rounds/{id}` (`smp.round.read`); `POST .../{id}/send` (`smp.round.edit`); `POST .../{id}/approve` + `POST .../{id}/reject` body `{reason}` (`smp.round.approve`).

**i18n:** `sampling.detail.*`, `sampling.actions.{send,sending,approve,approveConfirm,reject,rejectReason,rejecting,noPermHint}`, `sampling.errors.{invalidState,makerChecker,conflict,generic,network,reasonRequired}` (+bn).

**E2E touchpoints:** `screens.spec.ts` += lifecycle probe (merchandiser creates+sends; approver approves a seeded Sent round; reject-with-reason path; wrong-role probe: merchandiser sees approve disabled/absent per pattern choice — pin the chosen behavior); `screenshots.spec.ts` += detail ×4; `wave1-a11y.spec.ts` += axe on `/sampling` routes.

**Design/UX confirm:** decision panel focus/Escape discipline; banner `role="alert"`; timestamp formatting (UTC → locale, house date style); Rejected state shows reason prominently.

- [x] **Step 1:** Implement actions + component + page; build + lint + vitest → green.
- [x] **Step 2:** Route check: full journey live — SMP-001 (Sent): approver approves → badge flips; second Sent round: reject with reason → Rejected + reason callout; Draft: send → Sent.
- [x] **Step 3:** Design/UX confirm (Review Focus 1 + 5).
- [x] **Step 4:** Commit `feat(sampling): round detail — send/approve/reject decision actions`.

### Task 5: Wave 1 gate (sampling)

- [x] **Step 1:** Full web gate: `npm run build` + `npm run lint` + `npm test` (vitest) + `npx playwright test` (all specs incl. new probes; axe clean) + `bash scripts/smoke.sh` — all green, foreground, servers stopped after.
- [x] **Step 2:** Fix any findings (rides a `fix(sampling): …` commit).
- [x] **Step 3:** Push; ledger wave in `docs/ROADMAP.md` one-liner (sampling screens landed).

---

### Task 6: Production scaffold — types, nav, icon, dict skeleton, states trio

**Files:** mirror Task 1 with: `lib/production.ts` — `ProductionOrderDto { id; code; styleVersionId; facilityId: string | null; plannedQty: number; orderDate: string; dueDate: string; status: "Draft" | "Released" | string; revision; releasedAtUtc: string | null }`, `ProductionOrderCreateRequest { code?; styleVersionId; facilityId?; plannedQty; orderDate; dueDate }`; nav row `{ href: "/production", dictKey: "production", icon: ProductionIcon, perm: "eng.order.read" }`; `ProductionIcon` (gear/factory-flow stroke); `nav.production` + `production.*` dict skeleton (bn+en); `components/production/ProductionStates.tsx` (trio + `ProductionStatusBadge` Draft neutral/Released success + `productionHref`).

- [x] **Step 1:** Implement; build → green. **Step 2:** Commit `feat(production): production module scaffold — wire types, nav, icon, dict skeleton`.

### Task 7: `/{lang}/production` — orders list

**Files:** `app/[lang]/(full)/production/page.tsx` (mirror Task 2 against `GET /api/v1/eng/production-orders`, `eng.order.read`; columns: code, plannedQty (`formatQty` import from `lib/costing.ts` — documented reuse), dueDate, status; New gated `eng.order.create`).

**E2E touchpoints:** nav + demo row PRO-001 (Released, success badge) probes; screenshots ×4.

- [x] **Step 1:** Implement. **Step 2:** Route check en/bn (PRO-001 visible; curl 200+`PRO-001`). **Step 3:** Design/UX confirm. **Step 4:** Commit `feat(production): production orders list page`.

### Task 8: `/{lang}/production/new` — create production order

**Files:** `components/production/CreateOrderPanel.tsx` (code optional, Approved-version select, facility select optional (`GET /org/facilities` — labels degrade per R-FE-7), plannedQty number, orderDate + dueDate date inputs); `lib/actions/production.ts` (+`createProductionOrder` gated `eng.order.create`; branches: `VALIDATION_FAILED` fieldErrors (plannedQty ≤ 0, dueDate < orderDate), `ENG_ORDER_CODE_TAKEN`, `STYLE_VERSION_NOT_APPROVED`, 404 version → banner); `app/[lang]/(full)/production/new/page.tsx`; dict keys.

**E2E touchpoints:** create happy path lands on detail; qty-0 and due-before-order field errors pinned.

- [x] **Step 1:** Implement (+vitest if a pure helper earns it). **Step 2:** Route check live round-trip. **Step 3:** Design/UX confirm. **Step 4:** Commit `feat(production): create production order capture form`.

### Task 9: `/{lang}/production/[id]` — order detail + release action

**Files:** `lib/actions/production.ts` (+`releaseProductionOrder(lang, id)` gated `eng.order.release`; branches `INVALID_STATE`, `MAKER_CHECKER_VIOLATION`, `ENG_ORDER_REVISION_CONFLICT` → conflict banner, generic); `components/production/ProductionActions.tsx` (Draft → Release confirm panel mirroring `CostingActions` approve panel minus revision note; Released → none); `app/[lang]/(full)/production/[id]/page.tsx` (`instant = false`, facts dl: code, version label, facility, plannedQty, orderDate, dueDate, releasedAtUtc when set; badge; actions).

**E2E touchpoints:** release journey live (Draft → Released flips badge); maker-checker probe (creator's own Draft shows the guard banner path — seeded data note: PRO-001 is already Released, use a fresh Draft); screenshots ×4; axe on `/production` routes.

- [x] **Step 1:** Implement. **Step 2:** Route check live journey. **Step 3:** Design/UX confirm. **Step 4:** Commit `feat(production): order detail — release decision action`.

### Task 10: Wave 2 gate (production)

- [x] **Step 1:** Full web gate (build/lint/vitest/E2E/smoke) green. **Step 2:** Fixes if any. **Step 3:** Push; roadmap one-liner.

---

### Task 11: Shipment scaffold — types, nav, icon, dict skeleton, states trio `[LANDED 2026-12-01]`

**Precondition:** shipment backend wave landed (verify `GET /api/v1/shp/shipments` responds; catalogue 33→37 seeded). Reconcile this plan's wire shapes against the landed `ShpDtos.cs` first; ledger any drift here.
**Files:** mirror Task 1 with: `lib/shipment.ts` — `ShipmentDto { id; code; customerOrderId; facilityId: string | null; cartons: number; shipmentDate: string; carrier: string | null; consignmentNo: string | null; status: "Draft" | "Dispatched" | "Delivered" | string; revision; dispatchedAtUtc: string | null; deliveredAtUtc: string | null }`, `ShipmentCreateRequest { code?; customerOrderId; facilityId?; cartons; shipmentDate; carrier?; consignmentNo? }`; nav row `{ href: "/shipment", dictKey: "shipment", icon: ShipmentIcon, perm: "shp.shipment.read" }`; `ShipmentIcon` (truck/box stroke); `nav.shipment` + `shipment.*` skeleton; `components/shipment/ShipmentStates.tsx` (trio + `ShipmentStatusBadge` Draft neutral / Dispatched warning / Delivered success + `shipmentHref`).

- [x] **Step 1:** Reconcile contract; implement; build → green. **Step 2:** Commit `feat(shipment): shipment module scaffold — wire types, nav, icon, dict skeleton`.

### Task 12: `/{lang}/shipment` — consignments list `[LANDED 2026-12-01]`

**Files:** `app/[lang]/(full)/shipment/page.tsx` (mirror Task 2 against `GET /api/v1/shp/shipments`, `shp.shipment.read`; columns: code, consignmentNo, cartons, shipmentDate, status; New gated `shp.shipment.create`).

**E2E touchpoints:** nav + demo row SHP-001 (Dispatched, warning badge) probes; screenshots ×4.

- [x] **Step 1:** Implement. **Step 2:** Route check en/bn (SHP-001; curl 200+`SHP-001`). **Step 3:** Design/UX confirm. **Step 4:** Commit `feat(shipment): shipments list page`.

### Task 13: `/{lang}/shipment/new` — create consignment `[LANDED 2026-12-01]`

**Files:** `components/shipment/CreateShipmentPanel.tsx` (code optional, customer-order select over Confirmed orders only — `GET /api/v1/ord/orders` client-filtered `status === "Confirmed"` with the order code as label (R-FE-7 degrade), facility optional, cartons positive int, shipmentDate date, carrier + consignmentNo optional text); `lib/actions/shipment.ts` (+`createShipment` gated `shp.shipment.create`; branches: `VALIDATION_FAILED` fieldErrors, `SHP_SHIPMENT_CODE_TAKEN`, `ORDER_NOT_CONFIRMED` banner, 404 order → banner); page + dict keys.

**E2E touchpoints:** create against ORD-001 (Confirmed) round-trips; select lists only Confirmed orders; cartons-0 field error pinned.

- [x] **Step 1:** Implement. **Step 2:** Route check live round-trip. **Step 3:** Design/UX confirm. **Step 4:** Commit `feat(shipment): create shipment consignment capture form`.

### Task 14: `/{lang}/shipment/[id]` — consignment detail + dispatch/deliver actions `[LANDED 2026-12-01]`

**Files:** `lib/actions/shipment.ts` (+`dispatchShipment(lang, id)` gated `shp.shipment.dispatch` — the decision, maker-checker banner branch; +`deliverShipment(lang, id)` gated `shp.shipment.edit` — operational, NO maker-checker branch; both: `INVALID_STATE`, `*_REVISION_CONFLICT` conflict banner, generic); `components/shipment/ShipmentActions.tsx` (Draft → Dispatch confirm panel; Dispatched → Deliver button with the operational-hint copy ("the warehouse confirms receipt"); Delivered → none; perms computed independently — a user with edit but not dispatch sees only what they hold); `app/[lang]/(full)/shipment/[id]/page.tsx` (`instant = false`; facts dl: code, order label via `/ord/orders` degrade, facility, cartons, shipmentDate, carrier, consignmentNo, lifecycle timestamps; badge; actions).

**E2E touchpoints:** dispatch journey (fresh Draft → Dispatched badge flip; maker-checker probe); deliver journey (SHP-001 → Delivered final, actions disappear); double-deliver → INVALID_STATE banner pin; screenshots ×4; axe on `/shipment` routes.

**Design/UX confirm (extra):** the dispatch/deliver asymmetry must READ in the UI — dispatch is a confirm panel (decision weight), deliver is a plain button with a one-line hint (R-SHP-3 semantics made visible).

- [x] **Step 1:** Implement. **Step 2:** Route check live journeys. **Step 3:** Design/UX confirm (Review Focus 1 + 5 + asymmetry note). **Step 4:** Commit `feat(shipment): consignment detail — dispatch decision and deliver confirmation`.

### Task 15: Wave 3 gate (shipment) `[LANDED 2026-12-01]`

- [x] **Step 1:** Re-verify PENDING-SHIPMENT tags all reconciled (no drift left). **Step 2:** Full web gate green. **Step 3:** Fixes if any. **Step 4:** Push; roadmap one-liner (shipment screens landed; pilot screen set complete).

---

### Task 16: Close-out ledger

- [x] **Step 1:** `docs/ROADMAP.md` — mark the screen waves landed; carry the deferred list forward untouched: onboarding UI (+provisioning API), CI pipeline, per-tenant locale negotiation, seed password rotation (deploy-gated).
- [x] **Step 2:** Commit `docs(roadmap): frontend waves — SMP/ENG/SHP screens landed`.

## Explicitly deferred (mention only — not this plan)

Onboarding UI + provisioning API; CI (local gates only, nightly k6 tier); per-tenant locale negotiation (bn users bookmark `/bn`); seed password rotation; in-place CST line editing; actual-vs-standard variance; facility-level scoping (R-ENG-7/R-SHP-7); shipment line-level pack lists (R-SHP-1).
