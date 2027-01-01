# Production Backend (ENG) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Land the production module's release surface — production orders pinning an approved style version, with the release command freezing the engineering reference — backend-only (owner ordering: all backend APIs before any frontend).

**Architecture:** New module `Rmg.Modules.Production` mirroring the Costing/Sampling slice shape: one aggregate `ProductionOrder` + `production_order` table (public schema), Draft → Released (final), raw cross-module reads, audit + outbox per command, additive permissions (29 → 33), demo seed PRO-001. No web screens in this wave.

**Tech Stack:** .NET 11 / EF Core 10 + Npgsql 10.0.3 / xUnit. No new dependencies.

**Spec:** ENG-0433..0440 (Production order release — verified against the docx 2026-11-30). House patterns: the Sampling slice (SamplingService/SamplingController/SamplingEndpointTests) — the closest shape (single aggregate, one decision command).

## Binding rulings (ledger these on execution)

- **R-ENG-1 scope:** pilot = the production order + its release decision. The spec's route/BOM snapshot/reservations are DEFERRED (ledger): the order pins `style_version_id` (whose released BOM is the engineering reference — the invariant "released order freezes critical engineering revisions" is satisfied by the immutable version reference; BOM snapshot tables arrive with the cutting wave).
- **R-ENG-2 names:** routes `/api/v1/eng/production-orders`; table `production_order` (public); event `eng.production.order.release.changed.v1`; audit entityType `eng.production_order`, commands `eng.production_order.create|release`.
- **R-ENG-3 state machine:** Draft → Released, final (no reverse/cancel in pilot — ledger; a cancelled order is handled by not releasing and creating replacements, mirroring sampling's new-round rule). Release = the single decision command: maker-checker-guarded (creator cannot release own order when the tenant flag is on), NOT revision-guarded (xmin backstop only, R-SMP-5 precedent).
- **R-ENG-4 permissions:** 4 new codes → catalogue 29 → 33: `eng.order.read/create/edit/release`. Grants: Merchandiser += read/create/edit; Approver += read/release. Release gated by `eng.order.release`.
- **R-ENG-5 gates:** create requires the style version Approved (404 unknown / 422 STYLE_VERSION_NOT_APPROVED — you produce an approved design) AND a positive planned quantity (400 field error) AND a non-empty due date. Junk round…—junk `facilityId`/dates → VALIDATION_FAILED per-field.
- **R-ENG-6 demo seed:** `DemoProductionSeedAsync` — PRO-001 (Released) against STY-001 v1, own guard + soft skips, boot call guarded on the production migration id.
- **R-ENG-7 wire shape:** facilityId binds `Guid?` (the costing lesson: nullable ids in the contract); the integration tests mirror the client wire shape.

## Global Constraints

- Identical to the sampling plan's Global Constraints (net11.0 pins, EF10/Npgsql 10.0.3, envelope, tenant_id/UTC rules, single public schema, TDD, Conventional Commits + `Co-Authored-By: Claude Fable 5.2 <noreply@anthropic.com>`, backend-first ordering).

## Review Focus

1. **Release-after-release** — double release → `INVALID_STATE`, no second event/audit (state-table pin).
2. **Order code race** — concurrent creates → `ENG_ORDER_CODE_TAKEN` (23505 → house problem).
3. **Cross-tenant order id** — 404 problem+json, indistinguishable.
4. **TenantScopedDbContext filter block** — must exist (costing/sampling lesson) — reviewer check + pagination test would return empty without it.
5. **Facility scoping** — facilityId is stored and echoed but NOT enforced as a query filter in the pilot (tenant is the boundary; facility-level scoping arrives with floor execution) — ledgered limitation, reviewer verifies the limitation is DOCUMENTED not silent.

---

### Task 1: Production domain + unit tests

**Files:** Create `src/Modules/Production/{Domain/ProductionOrder.cs, Contracts/EngDtos.cs, Contracts/IProductionApi.cs}`; Test `tests/Unit/ProductionStateTests.cs`.

**Interfaces (produces):** `ProductionOrder : TenantEntity` — Code, StyleVersionId, FacilityId (Guid?), PlannedQty decimal(18,0) > 0 (service + DB CHECK), OrderDate DateOnly, DueDate DateOnly, Status ("Draft"), ReleasedAtUtc?; method `Release(actor, now)` (Draft only → InvalidStateProblem; sets ReleasedAtUtc). DTOs: `ProductionOrderCreateRequest(string? Code, Guid StyleVersionId, Guid? FacilityId, decimal PlannedQty, DateOnly OrderDate, DateOnly DueDate)`, `ProductionOrderDto(Id, Code, StyleVersionId, FacilityId?, PlannedQty, OrderDate, DueDate, Status, Revision, ReleasedAtUtc?)`.

- [x] **Step 1:** Failing `tests/Unit/ProductionStateTests.cs` — Draft→Release ok (ReleasedAtUtc set); Released→Release throws InvalidStateProblem (exact-type pin).
- [x] **Step 2:** Run → FAIL. Watch. **Step 3:** Implement. **Step 4:** Run → PASS.
- [x] **Step 5:** Commit `feat(production): production order domain and state machine`.

### Task 2: Tables, module plumbing, command surface

**Files:** Create module Infrastructure (`ProductionConfigurations.cs` — table `production_order`, CHECKs `ck_production_order_status IN ('Draft','Released')` + `ck_production_order_qty > 0`, unique (tenant_id, code), AK (tenant_id, id); `ProductionRepository.cs`; `ProductionConfig.cs` — AddProductionApi), Application (`ProductionService.cs` + `IProductionRepository` + `EngStyleVersionRef`), `src/Api/Controllers/ProductionController.cs`; Modify `RmgDbContext.cs`, `TenantScopedDbContext.cs` (+filter block — costing lesson), `Database.csproj`, `Api.csproj`, `Program.cs` (Api: AddProductionApi + boot demo guard on the production migration id; Database: reset-path demo call), `Seeder.cs` (4 rows + grants + `DemoProductionSeedAsync` + using), `DbReset.cs` (whitelist += production_order); Migrations: scaffold `ProductionTables` + hand-written `99991231235962_005_ProductionFks` (composite FK → style_version); Tests: `tests/Integration/Modules/Production/ProductionEndpointTests.cs` (lifecycle, gates, race, cross-tenant, pagination, demo seed — mirror SamplingEndpointTests), `PermissionMatrixTests.cs` (+4 probes, read sweep, write-chain), `SeedGrantsTests.cs` + `HarnessTests.cs` (29→33), `ContractTests.cs` (+5 paths, snapshot regen), Unit csproj + Integration csproj + RMG.slnx refs.

**Interfaces:** mirror SamplingService/SamplingRepository/SamplingController exactly (keyset page on code; raw-SQL style-version status; maker-checker raw read; 23505 → `ENG_ORDER_CODE_TAKEN`; validation order shape → duplicate → version; release command maker-checker-guarded; audit `eng.production_order.create|release`; SaveAsync wrap `ENG_ORDER_REVISION_CONFLICT`).

- [x] **Step 1:** Failing integration tests (13): `ProductionLifecycle_Create_Release`, `Release_Twice_422_INVALID_STATE`, `Release_WithoutPerm_403`, `Release_MakerChecker_422`, `Create_DraftVersion_422_STYLE_VERSION_NOT_APPROVED`, `Create_UnknownVersion_404`, `Create_ZeroQty_400`, `Create_BadDates_400` (due before order date), `Create_DuplicateCode_422`, `Concurrent_Creates_SameCode_Loser_Gets_House_4xx`, `CrossTenant_ProductionOrderId_404`, `List_Pagination_Cursor` (fixtures before PRO-001), `DemoSeed_ProducesPro001`.
- [x] **Step 2:** Run → FAIL. Watch. **Step 3:** Implement all + pins + snapshot regen. **Step 4:** `dotnet test` all four → PASS.
- [x] **Step 5:** Commit `feat(production): production orders — module, release surface, permissions, demo PRO-001`.

### Task 3: Gate + docs + push

- [x] **Step 1:** Full gate: 4 suites + web build/lint + vitest + E2E + smoke.
- [x] **Step 2:** ROADMAP status + plan checkboxes; commit `docs(roadmap): production backend landed` and push.

## Review Focus pins → tests

1. Release-after-release → `Release_Twice_422_INVALID_STATE` + state table (Tasks 1–2).
2. Race → `Concurrent_Creates_SameCode_Loser_Gets_House_4xx` (Task 2).
3. Cross-tenant → `CrossTenant_ProductionOrderId_404` (Task 2).
4. Filter block → reviewer check + pagination test (Task 2).
5. Facility limitation → documented in the controller/service comments (Task 2) — ledger entry, not a silent gap.

---

## Addendum (2026-12-31) — R-ENG-1's snapshot part landed

The history above is left as written. R-ENG-1 deferred the route/BOM snapshot/reservations; its **BOM snapshot** part landed on 2026-12-31 (branch `feat/production-bom-snapshot`): table `production_bom_snapshot`, the capture at release (`required_qty = qty_per_unit × planned_qty × (1 + waste_pct / 100)`, same transaction, `bomLineCount` on the release audit and outbox payloads), the `NO_RELEASED_BOM` release guard, the read `GET /api/v1/eng/production-orders/{id}/bom` (`Snapshot` / `Preview` / `None`), the seeded material list on demo order PRO-001, and the "Material list" card on the order's detail page. One consequence for the ruling's wording: an order is still *created* against an Approved version without a BOM, but it can no longer be *released* without a Released BOM on that version. Still deferred under R-ENG-1: routes, reservations / material readiness and the capacity gate. Numbers and decisions: the ROADMAP entry "Production BOM snapshot LANDED (2026-12-31)".
