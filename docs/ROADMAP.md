# RMG Pilot — Roadmap & Testing Plan (2026-11-29)

Owner-facing working document. Every wave ends gate-green (suites + web build/lint + E2E + smoke as applicable) and is committed + pushed to `origin main` before the next wave starts (standing order in `CLAUDE.md`).

**Status (2026-11-29):** Wave 0 landed @ `61ccee2`/`92f17ff`; **Wave 1 LANDED @ `3164c34`** (account, materials, users+status endpoint, audit viewer+endpoint, facilities, vitest/axe/screenshot riders — gate: Unit 26 / Security 4 / Integration 83 / Contract 1 / vitest 11 / E2E 68 / smoke 18, all green; final opus review fixed audit tie/cursor/sidebar findings). Two roadmap assumptions were corrected on the way: the users activate/deactivate endpoint and the audit read endpoint did not exist and were built (`POST /iam/users/{id}/status`, `GET /audit/events`); the audit nav is permission-driven (`audit.read` is seeded to all pilot roles), not Admin-only. **Wave 2 LANDED @ `235b92e`/`ad70098`** (permission-matrix sweep over all 21 catalogue codes, cross-tenant `GET {id}` sweep completed with BOM, error-path survey — Integration 112). **Wave 3 LANDED COMPLETE @ `7745d0b` + `b0e797f`/`a38cc7b`/`7c1cd6b`/`dc87c06`/`bb79db0`** (items 1/2/6/7 @ `7745d0b`; item 3 global rate-limit bucket @ `7c1cd6b`; item 4 outbox `SKIP LOCKED` + continuous drain @ `dc87c06`; item 5 stranded-claim TTL sweeper @ `bb79db0`; k6 harness + Workers `RMG_ENV_FILE` isolation @ `b0e797f`/`a38cc7b` — final gate: Unit 26 / Security 4 / Integration 115 / Contract 1 / web build+lint / E2E 69 / smoke 18, all green). **Wave 4 baseline TAKEN** (`docs/LOAD-BASELINE.md`): measured at pin `a38cc7b` vs post-hardening `bb79db0` — all latency budgets pass with order-of-magnitude headroom both sides; outbox drain went from FAIL (~4 rows/s, ~35 min projected for 10k) to PASS (10k in 5 s); the global bucket sheds single-user overload with 429s instead of slowing served requests. Wave 4 remaining: CI nightly k6 smoke tier (deferred beyond pilot). **Parked-minors sweep LANDED @ `9b2665e`/`11dd2d7`/`f4ef353` (2026-11-30)**: dialog key handlers get topmost-overlay coordination (co-open focus yank closed — `lib/dialogKeys` + vitest), held-Tab auto-repeat parks at the wrap edge, tour modal aria bundle (live step counter + describedBy), SeedGrants one-role-per-user clean assert, and Identity mutations now write audit rows (`iam.user.create/roles.set/status.set`, pinned through the audit viewer endpoint) — final review Approved, gate: Unit 26 / Integration 116 / Contract 1 / Security 4 / web build+lint / E2E 69 / smoke 18 all green. Already-closed-on-audit: tour-bake screenshots fix (landed with Wave 1's sweep) and the `statePath` param (Wave 1's screens.spec uses it). Remaining local work: seed password rotation (deploy-gated).

**Costing pilot slice LANDED (2026-11-30, plan `2026-11-30-costing.md`)** — the first beyond-pilot module, built backend-first per the owner's ordering: full CST API (`GET/POST /cst/cost-sheets`, `GET /{id}`, `/{id}/submit`, `/{id}/approve` — idempotent, maker-checker, quote-floor guard; permissions catalogue 21→25 with additive seed upgrade; tables `costing_sheet`/`costing_line` + fix-forward `AlterCostingAmountPrecision`; demo sheet CST-001 Submitted), then the web screens (list/form/detail) confirmed per-page live (en/bn). Live-drive findings fixed: nullable line-material contract (form wire shape), float-noise money formatting (formatMoney/formatQty/formatPct), approve-panel maker-checker false-copy, per-field line a11y wiring. Gate: Unit 38 / Integration 137 / Contract 1 / Security 4 / web build+lint / vitest 18 / E2E 69 / smoke 18, all green. Deferred within costing: in-place line editing (R-CST-3), actual-vs-standard variance (needs production data). **Next (owner ordering): ALL remaining backend APIs first — sampling → production → shipment — then frontend pages 1-by-1.**

**Sampling backend LANDED (2026-11-30, plan `2026-11-30-sampling-backend.md`)** — backend-only wave: `sampling_round` table (public) + `Rmg.Modules.Sampling` module; `GET/POST /api/v1/smp/sampling-rounds`, `GET /{id}`, `/{id}/send`, `/{id}/approve`, `/{id}/reject` (Draft → Sent → Approved | Rejected final; reject needs a reason → 400 field error; decisions maker-checker-guarded, NOT revision-guarded; junk round type → 400 field error); permissions catalogue 25→29 with additive seed upgrade; fix-forward `99991231235961_004_SamplingFks`; demo round SMP-001 (Fit, Sent) with boot guard. Note: the coding-spec docx has NO sampling volume — the module extends the spec per FND-029 (rulings R-SMP-1..7 in the plan). Gate green at close — fix round @ `852cab8` made the concurrent-create race pin truly concurrent (mutation-verified), final review Approved; closed 2026-11-30.

**Production backend LANDED (2026-11-30, plan `2026-11-30-production-backend.md`)** — backend-only wave: `production_order` table (public) + `Rmg.Modules.Production` module; `GET/POST /api/v1/eng/production-orders`, `GET /{id}`, `/{id}/release` (Draft → Released, final; release maker-checker-guarded, NOT revision-guarded — xmin backstop; create gates: style version not Approved → 422 `STYLE_VERSION_NOT_APPROVED`, unknown → 404, zero qty / due-before-order → 400 field errors; duplicate-code race → 422 `ENG_ORDER_CODE_TAKEN`); permissions catalogue 29→33 (`eng.order.read/create/edit/release`) with additive seed upgrade; scaffolded `ProductionTables` + hand-written `99991231235962_005_ProductionFks` (composite FK → style_version); TenantScopedDbContext filter block (costing lesson); demo order PRO-001 (Released) with boot guard. Ledgered: facilityId stored + echoed but NOT a query filter in the pilot (documented on controller + service — facility scoping arrives with floor execution); route/BOM snapshot deferred (R-ENG-1 — the pinned approved version's released BOM is the engineering reference). Gate: Unit 53 / Integration 171 / Contract 1 / Security 4 / web build+lint / vitest 18 / E2E 69 / smoke 18, all green.

**Shipment backend LANDED (2026-12-01, plan `2026-12-01-shipment-backend.md`)** — backend-only wave: `shipment` table (public) + `Rmg.Modules.Shipment` module; `GET/POST /api/v1/shp/shipments`, `GET /{id}`, `/{id}/dispatch`, `/{id}/deliver` (Draft → Dispatched → Delivered, Delivered final; dispatch is the single decision command — maker-checker-guarded, NOT revision-guarded (xmin backstop); deliver is operational, not a decision: `shp.shipment.edit`-gated, NO maker-checker, Dispatched-only; create gates: customer order Confirmed → else 404 unknown / 422 `ORDER_NOT_CONFIRMED`, zero cartons / bad shipment date → 400 field errors; duplicate-code race → 422 `SHP_SHIPMENT_CODE_TAKEN`); permissions catalogue 33→37 (`shp.shipment.read/create/edit/dispatch`) with additive seed upgrade; scaffolded `ShipmentTables` + hand-written `99991231235963_006_ShipmentFks` (composite FK → customer_order); TenantScopedDbContext filter block (costing lesson); demo SHP-001 (Dispatched, against ORD-001) with boot guard on the shipment migration id. Deferred (R-SHP-1): per-line carton/pack detail + delivery_schedule reconciliation — the consignment carries totals; line-level packs arrive with the frontend wave's needs. Gate: Unit 60 / Integration 190 / Contract 1 / Security 4 / web build+lint / vitest 18 / E2E 69 / smoke 18, all green. **Next (owner ordering): frontend waves 1-by-1 (plan `2026-12-01-frontend-waves.md`) — shipment screens among them.**

**Sampling screens LANDED (2026-12-01, plan `2026-12-01-frontend-waves.md` Tasks 1–5)** — first frontend wave: `/{lang}/sampling` keyset list (four UI states, New gated `smp.round.create`), `/new` capture form (Approved style versions, ROUND_TYPES, Idempotency-Key, code required — service rejects empty), `/[id]` detail with the decision trio send/approve/reject (maker-checker + INVALID_STATE banners, xmin conflict banner, reject-reason callout, disabled+title perm hints); nav row gated `smp.round.read`; dicts en+bn parity-pinned; badges Draft neutral / Sent warning / Approved success / Rejected error. Wave gate: web build green (96 routes) / lint 0 errors / vitest 18 / E2E 83 (gate fix: reject/left-Sent fixture rounds now actually sent — they stayed Draft; bn-aware Approve screenshot probe) / smoke 18, all green. Commits `c4edc94`→`b8bc3e3`. Production screens (Tasks 6–9) landed task-green behind it (`2e06782`→`9af2224`, wire-shapes match EngDtos.cs; wave gate with probes next).

**Production screens LANDED (2026-12-01, frontend-waves Tasks 6–10)** — second frontend wave: `/{lang}/production` keyset list (code / plannedQty / dueDate / status, New gated `eng.order.create`), `/new` capture form (Approved style version select, optional facility, plannedQty + order/due dates; zero-qty and due-before-order field errors pinned), `/[id]` detail with the release decision (confirm panel, maker-checker + INVALID_STATE banners, xmin conflict banner, disabled+title perm hint — merchandiser holds create but no release, approver releases); wire types match `EngDtos.cs` field-for-field; badges Draft neutral / Released success. Wave gate: web build green (96 routes) / lint 0 errors / vitest 18 / E2E 92 (probes: nav link, bn labels, create field errors + Draft, approver release journey, axe sweep incl. Released detail) / smoke 18, all green. Commits `2e06782`→ wave-gate probe commit.

**Shipment screens LANDED (2026-12-01, frontend-waves Tasks 11–15) — pilot screen set COMPLETE** — third frontend wave: `/{lang}/shipment` keyset list (code / consignment no. / cartons / ship date / status, New gated `shp.shipment.create`), `/new` capture form (Confirmed customer orders only, via the landed `/ord/customer-orders`; cartons positive int; carrier + consignment no. optional), `/[id]` detail with the two-gate asymmetry made visible — dispatch = confirm panel (decision weight, `shp.shipment.dispatch`, maker-checker banner branch), deliver = plain button with the warehouse-receipt hint (`shp.shipment.edit`, operational, no maker-checker); perms computed independently (merchandiser creates + delivers, approver dispatches); wire types match `ShpDtos.cs` field-for-field; badges Draft neutral / Dispatched warning / Delivered success. Wave gate: web build green / lint 0 errors / vitest 18 / E2E 102 (probes: nav, bn, cartons-0 field error + Draft, approver dispatch journey, merchandiser deliver journey on a timestamped fixture — SHP-001 stays Dispatched for probes/a11y — axe incl. the Dispatched detail) / smoke 18, all green. Commits `974fd44`→ wave-gate probe commit, merged into main with union-resolved nav/icons/dicts.

**Frontend waves COMPLETE (2026-12-01)** — SMP/ENG/SHP screens all landed per the owner's backend-first ordering (plan `2026-12-01-frontend-waves.md`, 16/16 tasks). Owner rulings pinned mid-flight: perm-less gated actions = list hide / detail disable+title; per-page design confirms self-reviewed against the plan's Review Focus. Still deferred beyond pilot (carried forward untouched): onboarding UI + provisioning API (NEXT per owner ruling), CI pipeline, per-tenant locale negotiation, seed password rotation (deploy-gated).

**Onboarding + provisioning slice LANDED (2026-12-07, plan `2026-12-01-onboarding-provisioning.md`, tasks 1-7)** — self-serve workspace signup: public `POST /api/v1/org/tenants/signup` (tenant + pilot role catalogue + admin in ONE store call; anonymous by design, TenantResolutionMiddleware pass-through), cross-tenant login disambiguation (password verified across every tenant the email exists in BEFORE tenant names are revealed; ambiguity is a 200 data envelope, never an error; `tenantId` picks the verifying tenant), web `/signup` page + proxy + login tenant picker (en/bn, axe-clean). Built with owner-directed subagent fan-out (T5/T6 in isolated worktrees, integrated + gate-verified on main). Gate: Unit 66 / Integration 198 (incl. 3 disambiguation tests, RED witnessed) / Security 6 / Contract 1 (OpenAPI snapshot refreshed same-commit) / web build+lint / vitest 18 / E2E 109 (signup cookie-survival + genuine 2-option picker journeys; signup pages in the a11y sweep) / smoke 24 (6 new onboarding probes), all green. A11y fix on the way: signup's have-account link rests on `text-foreground` — `text-primary` (#5d87ff) is 3.29:1 on white, below the 4.5 floor (same latent pattern sits in LoginForm, unswept). Still deferred: admin console, invites, email verification.
**Planned next (owner-directed, 2026-12-08, NOT STARTED — recorded only, no tasks written yet): form-preservation + editability + searchable-dropdowns wave.** Three app-wide requirements covering EVERY module's screens and API (buyers, materials, styles/BOM, orders, costing, sampling, production, shipment, users, auth/signup):

1. **Validation errors must never clear a form.** Today a failed create wipes every field: React 19 auto-resets uncontrolled `<form action>` inputs when the server action resolves, and the error states the actions return carry no submitted values, so there is nothing to re-render into the inputs. Required behavior: on ANY validation failure (422 field errors, code-taken, business-rule rejections) the form re-renders with ALL previously entered values intact and ONLY the failed field(s) show error text (the existing per-field `aria-invalid`/`aria-describedby` wiring stays). Fix shape: each form state carries the submitted values back and every input renders `defaultValue` from state. Dynamic row sets (buyer contacts, order variant grid) must survive error re-renders too. Scope: every form in `apps/web/src/components/` (BuyerForm, MaterialForm, StyleForm, BomForms add-line, OrderForm, CostingForm, CreateRoundPanel, CreateOrderPanel, CreateShipmentPanel, UserForm, SignupForm).
2. **Every record can and must be editable — update operations everywhere.** Each entity gets an edit path: a backend update endpoint gated by the module's existing edit/manage perm, plus an edit affordance on the detail page. Missing today: buyer edit, material edit, style/BOM-line edit (BOM lines are add-only; the in-place costing line edit R-CST-3 is still deferred), order edit while Draft, and field edits on sampling rounds / production orders / shipments before their decision commands. House rules carry over unchanged: xmin revision guard → 409 on conflict, audit + outbox event per update, lifecycle respected (edit blocked after final/approved states per each state machine), field errors rendered per item 1.
3. **All dropdowns become searchable.** Every `<select>` becomes a type-to-filter searchable dropdown. Current select inventory (8 files): OrderForm (buyer, style version), MaterialForm (base UOM), StyleForm (buyer), BomForms (material, UOM), CostingForm (version, material, UOM), CreateRoundPanel (style version, round type), CreateOrderPanel (style version, facility), CreateShipmentPanel (customer order). The no-new-dependencies constraint stands, so this is ONE shared hand-rolled accessible combobox component (text input filtering a listbox, `aria-expanded`/`aria-activedescendant`, arrow/Enter/Escape keyboard nav) in `apps/web/src/components/`; en/bn label localization and the axe sweep must stay green. New forms after this wave use the component, not raw `<select>`.

## Wave 0 (2026-11-29) — land the single-schema refactor — DONE

The uncommitted ~31-file refactor (all pilot tables moved to `public`; scaffolded `InitialCreate` + hand-written `CrossModuleFks` doing the UOM seed and composite FKs; `DbReset` whitelist drops; `DbBootstrapper` ensures DB exists).

- **Gate:** stop stale `Api`/`Workers` → `dotnet build RMG.slnx` → Unit / Contract / Integration / Security suites → web build + lint → full E2E (30) → smoke (18) — all green on the working tree.
- Then: commit (`feat(database): unify pilot tables into public schema` + docs commit for `CLAUDE.md`) → push → restart the app via `start-dev.bat`.
- Known follow-up (rides Wave 3): `DbReset` still leaves legacy per-module schemas (`org`/`iam`/…) in place on old-layout DBs — today's reset trap. Add legacy-schema drop to `reset`.

## Wave 1 — the missing screens (backend exists, UI doesn't)

| Task | Size | Notes |
|---|---|---|
| Account page (avatar button → profile: name, email, role, tenant) | S | Data already in session; no new backend |
| Materials management UI (`pdm.material.*`) | M | List + create; BOM add-line already consumes materials |
| Users admin UI (`iam.user.*`) | M | List, create, activate/deactivate, role assign; Admin-only nav entry |
| Audit log viewer (`audit.read`) | M | Read-only table + filter; Admin-only |
| Facilities view (`org.read`) | S | Read-only list + facility detail stub |

- **Testing riders (land with the screens):** Playwright spec per new screen (role/aria-based, house conventions); axe a11y + contrast check wired into the E2E run; screenshots sweep extended to the new pages × en/bn × light/dark; minimal vitest setup for pure web logic only (`api.ts` envelope parsing, `can()` helper, order variant-matrix validation) — components stay E2E-tested.
- **Gate:** all existing suites green + new E2E specs green + axe finds no Serious/Violation + UI/UX review pass (design-guidelines review per screen, en/bn screenshots reviewed).

## Wave 2 — backend test depth

- Permission-matrix integration test: parametrize all 21 permission codes × their endpoints (allow + deny paths) — closes the biggest coverage gap cheaply.
- Idempotency replay + cross-tenant `GET {id}` sweeps extended to every module endpoint.
- Error-path coverage: each `RmgProblemException` code asserted at least once through the HTTP surface.
- **Gate:** Integration suite ≥ ~110 tests green; Contract snapshot still matches (OpenAPI stays honest automatically).

## Wave 3 — hardening (risk order)

1. Duplicate-create race: map unique-violation to clean 409/422 problem responses (S/M) — users hit this today.
2. `DbReset` drops legacy schemas (S) — heals old-layout dev DBs.
3. Global rate-limit bucket (M) — replaces per-endpoint limiting.
4. Outbox `SKIP LOCKED` (M) — throughput under batch load.
5. Stranded-claim TTL sweeper (M).
6. Email-only login decision + implementation (S decision, M impl).
7. Backup/restore runbook for PostgreSQL (S).
- **Gate:** Security + Integration suites extended for each fix; full gate green.

## Wave 4 — load testing (baseline → harden → re-measure)

- **Tool: k6** (single binary on Windows, JS scenarios, CI-friendly; repo already has Node).
- Harness: `tests/load/*.js` + `scripts/load.sh`; target: API in Release build on a dedicated scratch DB (never the dev DB).
- Scenarios & budgets:

| Scenario | Tiers | Budget |
|---|---|---|
| Login burst | 10/50/100 VUs | p95 < 500 ms, errors < 0.1% |
| Paginated lists (buyers/orders) | 10/50/100 | p95 < 300 ms |
| Order capture → confirm (idempotency path) | 10/50 | p95 < 500 ms, zero double-confirms |
| Outbox worker throughput | backlog 10k | drain < 60 s |
| Dashboard aggregates | 10/50 | p95 < 400 ms |

- **Sequence:** baseline measurement runs at Wave-3 start; re-measure after hardening items 1/3/4 land; budgets become the regression bar.
- **CI (later):** nightly k6 smoke-tier run only.

## Testing at a glance

| Layer | Tool | Where | When it runs |
|---|---|---|---|
| Backend unit | xUnit | `tests/Unit` | every gate |
| Contract | xUnit + OpenAPI snapshot | `tests/Contract` | every gate |
| Backend integration | xUnit + WebApplicationFactory | `tests/Integration` | every gate |
| Security | xUnit | `tests/Security` | every gate |
| E2E | Playwright (prod `next start`) | `tests/E2E` | every gate |
| Smoke | curl script | `scripts/smoke.sh` | every gate |
| Frontend unit (new, Wave 1) | vitest (pure logic only) | `apps/web` | every gate |
| A11y/UX (new, Wave 1) | axe in Playwright + screenshot review | `tests/E2E` | per screen wave |
| Load (new, Wave 4) | k6 | `tests/load` | baseline + after hardening |

## Deferred beyond pilot

Costing/sampling/production/shipment modules; onboarding admin console / invites / email verification; CI pipeline itself (local gates only for now); per-tenant locale negotiation (bn users bookmark `/bn`).
